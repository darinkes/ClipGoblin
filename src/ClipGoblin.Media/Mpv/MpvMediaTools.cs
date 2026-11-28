using System.Globalization;
using ClipGoblin.Core.Library;

namespace ClipGoblin.Media.Mpv;

/// <summary>
/// Probes videos and writes thumbnails with a headless libmpv instance, so the app does not need
/// to ship ffmpeg.exe and ffprobe.exe next to libmpv (which already contains ffmpeg).
/// </summary>
public sealed class MpvMediaTools
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    /// <summary>Reads duration, resolution, frame rate, codec and audio track count from the container.</summary>
    public Task<MediaInfo> ProbeAsync(string videoPath, CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Probe(videoPath, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Writes a JPEG thumbnail of the keyframe near <paramref name="atSeconds"/>.
    /// Seeking without hr-seek lands on a keyframe, so only one frame is decoded.
    /// </summary>
    public Task CreateThumbnailAsync(
        string videoPath,
        string outputJpegPath,
        double atSeconds,
        int width,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => CreateThumbnail(videoPath, outputJpegPath, atSeconds, width, cancellationToken), cancellationToken);
    }

    private static MediaInfo Probe(string videoPath, CancellationToken cancellationToken)
    {
        using var mpv = new HeadlessMpv();

        // mpv refuses a file with no selected track, so the video track stays on; paused with
        // the null output it decodes at most the first frame.
        mpv.SetOption("vo", "null");
        mpv.SetOption("ao", "null");
        mpv.SetOption("aid", "no");
        mpv.SetOption("sid", "no");
        mpv.SetOption("pause", "yes");
        mpv.Initialize();

        mpv.Command("loadfile", videoPath);
        mpv.WaitForFileLoaded(s_timeout, cancellationToken);

        double duration = ParseDouble(mpv.GetString("duration"));
        int trackCount = (int)ParseDouble(mpv.GetString("track-list/count"));

        int width = 0;
        int height = 0;
        int audioTracks = 0;
        double framesPerSecond = 0;
        string videoCodec = "";

        for (int index = 0; index < trackCount; index++)
        {
            string prefix = $"track-list/{index}/";
            string? type = mpv.GetString(prefix + "type");
            bool isCoverArt = mpv.GetString(prefix + "albumart") == "yes";

            if (type == "audio")
            {
                audioTracks++;
            }
            else if (type == "video" && !isCoverArt && videoCodec.Length == 0)
            {
                videoCodec = mpv.GetString(prefix + "codec") ?? "";
                width = (int)ParseDouble(mpv.GetString(prefix + "demux-w"));
                height = (int)ParseDouble(mpv.GetString(prefix + "demux-h"));
                framesPerSecond = ParseDouble(mpv.GetString(prefix + "demux-fps"));
            }
        }

        return new MediaInfo(duration, width, height, framesPerSecond, videoCodec, audioTracks);
    }

    private static void CreateThumbnail(
        string videoPath,
        string outputJpegPath,
        double atSeconds,
        int width,
        CancellationToken cancellationToken)
    {
        // The image output names its files 00000001.jpg and so on, so every call gets its own folder.
        string outputDirectory = Path.Combine(Path.GetTempPath(), "clipgoblin-thumb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(outputDirectory);
        try
        {
            using (var mpv = new HeadlessMpv())
            {
                mpv.SetOption("vo", "image");
                mpv.SetOption("vo-image-format", "jpg");
                mpv.SetOption("vo-image-jpeg-quality", "85");
                mpv.SetOption("vo-image-outdir", outputDirectory);
                mpv.SetOption("ao", "null");
                mpv.SetOption("aid", "no");
                mpv.SetOption("sid", "no");
                mpv.SetOption("hr-seek", "no");
                mpv.SetOption("start", Math.Max(0, atSeconds).ToString("0.###", CultureInfo.InvariantCulture));
                mpv.SetOption("frames", "1");
                mpv.SetOption("vf", $"scale=w={width}:h=-2");
                mpv.Initialize();

                mpv.Command("loadfile", videoPath);
                mpv.WaitForEndFile(s_timeout, cancellationToken);
            }

            string writtenPath = Path.Combine(outputDirectory, "00000001.jpg");
            if (!File.Exists(writtenPath))
            {
                throw new MpvException($"mpv wrote no thumbnail for {videoPath}", 0);
            }

            File.Move(writtenPath, outputJpegPath, overwrite: true);
        }
        finally
        {
            Directory.Delete(outputDirectory, recursive: true);
        }
    }

    private static double ParseDouble(string? text)
    {
        bool parsed = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value);
        return parsed ? value : 0;
    }
}
