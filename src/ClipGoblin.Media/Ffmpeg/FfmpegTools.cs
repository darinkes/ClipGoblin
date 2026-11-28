using System.Globalization;
using System.Text.Json;
using ClipGoblin.Core.Library;

namespace ClipGoblin.Media.Ffmpeg;

/// <summary>Runs the bundled ffmpeg/ffprobe (next to the app), falling back to the ones on PATH.</summary>
public sealed class FfmpegTools
{
    public FfmpegTools(string ffmpegPath, string ffprobePath)
    {
        FfmpegPath = ffmpegPath;
        FfprobePath = ffprobePath;
    }

    public string FfmpegPath { get; }
    public string FfprobePath { get; }

    public static FfmpegTools Locate() => new(Find("ffmpeg"), Find("ffprobe"));

    private static string Find(string tool)
    {
        var exe = OperatingSystem.IsWindows() ? tool + ".exe" : tool;
        var bundled = Path.Combine(AppContext.BaseDirectory, exe);
        return File.Exists(bundled) ? bundled : exe;   // bare name → resolved via PATH
    }

    /// <summary>Reads duration, resolution, frame rate, codec and audio track count.</summary>
    public async Task<MediaInfo> ProbeAsync(string path, CancellationToken ct = default)
    {
        var r = await ProcessRunner.RunAsync(FfprobePath,
        [
            "-v", "error", "-print_format", "json",
            "-show_entries", "format=duration:stream=codec_type,codec_name,width,height,avg_frame_rate",
            path,
        ], ct).ConfigureAwait(false);
        if (r.ExitCode != 0) throw new FfmpegException($"ffprobe failed: {r.StdErr.Trim()}");
        return ParseProbeJson(r.StdOut);
    }

    internal static MediaInfo ParseProbeJson(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        double duration = 0;
        if (root.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var d))
            double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out duration);

        int width = 0, height = 0, audio = 0;
        double fps = 0;
        string codec = "";
        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var s in streams.EnumerateArray())
            {
                var type = s.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                if (type == "audio") audio++;
                else if (type == "video" && codec.Length == 0)   // first video stream (cover art comes later)
                {
                    codec = s.TryGetProperty("codec_name", out var c) ? c.GetString() ?? "" : "";
                    width = s.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
                    height = s.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
                    fps = s.TryGetProperty("avg_frame_rate", out var f) ? ParseRate(f.GetString()) : 0;
                }
            }
        }
        return new MediaInfo(duration, width, height, fps, codec, audio);
    }

    private static double ParseRate(string? rate)
    {
        if (rate is null) return 0;
        var parts = rate.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var num)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var den)
            && den > 0)
            return num / den;
        return double.TryParse(rate, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>
    /// Writes a JPEG thumbnail of the keyframe near <paramref name="atSeconds"/>.
    /// Only keyframes are decoded, so this is fast even for 1440p60 recordings.
    /// </summary>
    public async Task CreateThumbnailAsync(string video, string outputJpeg, double atSeconds, int width, CancellationToken ct = default)
    {
        var tmp = outputJpeg + ".tmp.jpg";
        var r = await ProcessRunner.RunAsync(FfmpegPath,
        [
            "-hide_banner", "-loglevel", "error", "-nostdin",
            "-skip_frame", "nokey",
            "-ss", Math.Max(0, atSeconds).ToString("0.###", CultureInfo.InvariantCulture),
            "-i", video,
            "-frames:v", "1",
            "-vf", $"scale={width}:-2",
            "-q:v", "4",
            "-y", tmp,
        ], ct).ConfigureAwait(false);

        if (r.ExitCode != 0 || !File.Exists(tmp))
        {
            File.Delete(tmp);
            throw new FfmpegException($"ffmpeg thumbnail failed: {r.StdErr.Trim()}");
        }
        File.Move(tmp, outputJpeg, overwrite: true);   // never leave half-written thumbnails in the cache
    }
}

public sealed class FfmpegException(string message) : Exception(message);
