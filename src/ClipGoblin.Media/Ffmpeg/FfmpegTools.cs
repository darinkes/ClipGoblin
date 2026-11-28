using System.Globalization;
using System.Text.Json;
using ClipGoblin.Core.Library;

namespace ClipGoblin.Media.Ffmpeg;

/// <summary>Runs the bundled ffmpeg/ffprobe (next to the app), falling back to the ones on PATH.</summary>
public sealed class FfmpegTools(string ffmpegPath, string ffprobePath)
{
    public string FfmpegPath { get; } = ffmpegPath;

    public string FfprobePath { get; } = ffprobePath;

    public static FfmpegTools Locate()
    {
        return new FfmpegTools(FindTool("ffmpeg"), FindTool("ffprobe"));
    }

    /// <summary>Reads duration, resolution, frame rate, codec and audio track count.</summary>
    public async Task<MediaInfo> ProbeAsync(string videoPath, CancellationToken cancellationToken = default)
    {
        string[] arguments =
        [
            "-v", "error",
            "-print_format", "json",
            "-show_entries", "format=duration:stream=codec_type,codec_name,width,height,avg_frame_rate",
            videoPath,
        ];
        ProcessResult result = await ProcessRunner.RunAsync(FfprobePath, arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new FfmpegException($"ffprobe failed: {result.StandardError.Trim()}");
        }

        return ParseProbeJson(result.StandardOutput);
    }

    /// <summary>
    /// Writes a JPEG thumbnail of the keyframe near <paramref name="atSeconds"/>.
    /// Only keyframes are decoded (-skip_frame nokey), which makes this fast even for 1440p60 recordings.
    /// </summary>
    public async Task CreateThumbnailAsync(
        string videoPath,
        string outputJpegPath,
        double atSeconds,
        int width,
        CancellationToken cancellationToken = default)
    {
        // Write to a temporary file first so the cache never contains half-written thumbnails.
        string temporaryPath = outputJpegPath + ".tmp.jpg";
        string position = Math.Max(0, atSeconds).ToString("0.###", CultureInfo.InvariantCulture);
        string[] arguments =
        [
            "-hide_banner",
            "-loglevel", "error",
            "-nostdin",
            "-skip_frame", "nokey",
            "-ss", position,
            "-i", videoPath,
            "-frames:v", "1",
            "-vf", $"scale={width}:-2",
            "-q:v", "4",
            "-y", temporaryPath,
        ];
        ProcessResult result = await ProcessRunner.RunAsync(FfmpegPath, arguments, cancellationToken).ConfigureAwait(false);

        if (result.ExitCode != 0 || !File.Exists(temporaryPath))
        {
            File.Delete(temporaryPath);
            throw new FfmpegException($"ffmpeg thumbnail failed: {result.StandardError.Trim()}");
        }

        File.Move(temporaryPath, outputJpegPath, overwrite: true);
    }

    internal static MediaInfo ParseProbeJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        double duration = 0;
        if (root.TryGetProperty("format", out JsonElement format)
            && format.TryGetProperty("duration", out JsonElement durationElement))
        {
            duration = ParseDouble(durationElement.GetString());
        }

        int width = 0;
        int height = 0;
        int audioTracks = 0;
        double framesPerSecond = 0;
        string videoCodec = "";

        if (root.TryGetProperty("streams", out JsonElement streams))
        {
            foreach (JsonElement stream in streams.EnumerateArray())
            {
                string? type = GetString(stream, "codec_type");
                if (type == "audio")
                {
                    audioTracks++;
                }
                else if (type == "video" && videoCodec.Length == 0)
                {
                    // Only the first video stream counts; later ones are usually cover art.
                    videoCodec = GetString(stream, "codec_name") ?? "";
                    width = GetInt(stream, "width");
                    height = GetInt(stream, "height");
                    framesPerSecond = ParseFrameRate(GetString(stream, "avg_frame_rate"));
                }
            }
        }

        return new MediaInfo(duration, width, height, framesPerSecond, videoCodec, audioTracks);
    }

    private static string FindTool(string name)
    {
        string executable = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string bundled = Path.Combine(AppContext.BaseDirectory, executable);

        // A bare file name is resolved via PATH when the process starts.
        return File.Exists(bundled) ? bundled : executable;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out JsonElement value) ? value.GetString() : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.TryGetProperty(property, out JsonElement value) ? value.GetInt32() : 0;
    }

    /// <summary>Parses ffprobe frame rates such as "60/1" or "30000/1001".</summary>
    private static double ParseFrameRate(string? rate)
    {
        if (rate is null)
        {
            return 0;
        }

        string[] parts = rate.Split('/');
        if (parts.Length != 2)
        {
            return ParseDouble(rate);
        }

        double numerator = ParseDouble(parts[0]);
        double denominator = ParseDouble(parts[1]);
        return denominator > 0 ? numerator / denominator : 0;
    }

    private static double ParseDouble(string? text)
    {
        bool parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value);
        return parsed ? value : 0;
    }
}

public sealed class FfmpegException(string message) : Exception(message);
