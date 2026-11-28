using System.Diagnostics;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Ffmpeg;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.Tests;

/// <summary>
/// Compares the libmpv probe and thumbnails with ffprobe/ffmpeg on real recordings.
/// Opt-in because it needs the native deps and a folder of videos: set CLIPGOBLIN_COMPARE_DIR.
/// The videos are only read; thumbnails go to a temporary folder.
/// </summary>
public sealed class MpvMediaToolsComparisonTests : IDisposable
{
    private const int MaxFiles = 20;
    private const int ThumbnailWidth = 480;

    // CLIPGOBLIN_COMPARE_OUT keeps the thumbnails for a visual comparison.
    private readonly string? _keptOutputDirectory = Environment.GetEnvironmentVariable("CLIPGOBLIN_COMPARE_OUT");
    private readonly string _outputDirectory;

    public MpvMediaToolsComparisonTests()
    {
        _outputDirectory = string.IsNullOrEmpty(_keptOutputDirectory)
            ? Path.Combine(Path.GetTempPath(), "clipgoblin-compare-" + Guid.NewGuid().ToString("N"))
            : _keptOutputDirectory;
        Directory.CreateDirectory(_outputDirectory);
    }

    public void Dispose()
    {
        if (string.IsNullOrEmpty(_keptOutputDirectory))
        {
            Directory.Delete(_outputDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Mpv_matches_ffprobe_and_writes_thumbnails()
    {
        string? videoDirectory = Environment.GetEnvironmentVariable("CLIPGOBLIN_COMPARE_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(videoDirectory), "Set CLIPGOBLIN_COMPARE_DIR to a folder of recordings.");

        string[] videos = Directory.EnumerateFiles(videoDirectory!, "*.mp4", SearchOption.AllDirectories)
            .Take(MaxFiles)
            .ToArray();
        Assert.NotEmpty(videos);

        var ffmpeg = FfmpegTools.Locate();
        var mpv = new MpvMediaTools();
        var timings = new Dictionary<string, TimeSpan>();

        foreach (string video in videos)
        {
            MediaInfo expected = await MeasureAsync(timings, "ffprobe", () => ffmpeg.ProbeAsync(video));
            MediaInfo actual = await MeasureAsync(timings, "mpv probe", () => mpv.ProbeAsync(video));

            Assert.Equal(expected.DurationSeconds, actual.DurationSeconds, tolerance: 0.1);
            Assert.Equal(expected.Width, actual.Width);
            Assert.Equal(expected.Height, actual.Height);
            Assert.Equal(expected.FramesPerSecond, actual.FramesPerSecond, tolerance: 0.05);
            Assert.Equal(expected.VideoCodec, actual.VideoCodec);
            Assert.Equal(expected.AudioTracks, actual.AudioTracks);

            double position = Math.Min(5, expected.DurationSeconds / 3);
            string name = Path.GetFileNameWithoutExtension(video);
            string ffmpegThumbnail = Path.Combine(_outputDirectory, name + ".ffmpeg.jpg");
            string mpvThumbnail = Path.Combine(_outputDirectory, name + ".mpv.jpg");

            await MeasureAsync(timings, "ffmpeg thumbnail", () => ffmpeg.CreateThumbnailAsync(video, ffmpegThumbnail, position, ThumbnailWidth));
            await MeasureAsync(timings, "mpv thumbnail", () => mpv.CreateThumbnailAsync(video, mpvThumbnail, position, ThumbnailWidth));

            Assert.True(new FileInfo(mpvThumbnail).Length > 1000, $"mpv thumbnail of {name} is empty");
        }

        // Passing tests hide their output, so the timings optionally go to a report file.
        string? reportPath = Environment.GetEnvironmentVariable("CLIPGOBLIN_COMPARE_REPORT");
        if (!string.IsNullOrEmpty(reportPath))
        {
            IEnumerable<string> lines = timings.Select(entry =>
                $"{entry.Key}: {entry.Value.TotalMilliseconds / videos.Length:0} ms per file ({videos.Length} files)");
            File.WriteAllLines(reportPath, lines);
        }
    }

    private static async Task<T> MeasureAsync<T>(Dictionary<string, TimeSpan> timings, string operation, Func<Task<T>> action)
    {
        var stopwatch = Stopwatch.StartNew();
        T result = await action();
        timings[operation] = timings.GetValueOrDefault(operation) + stopwatch.Elapsed;
        return result;
    }

    private static async Task MeasureAsync(Dictionary<string, TimeSpan> timings, string operation, Func<Task> action)
    {
        var stopwatch = Stopwatch.StartNew();
        await action();
        timings[operation] = timings.GetValueOrDefault(operation) + stopwatch.Elapsed;
    }
}
