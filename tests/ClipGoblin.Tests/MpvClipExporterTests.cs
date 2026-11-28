using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Export;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.Tests;

/// <summary>
/// Exports real clips with libmpv. Opt-in because it needs the native deps and a video:
/// set CLIPGOBLIN_EXPORT_SOURCE to a recording that is at least 20 s long and has two audio tracks.
/// CLIPGOBLIN_EXPORT_EXTRA can list more sources (separated by ';') for the lossless test, e.g. OBS .mkv/.flv files.
/// Sources are only read; clips go to a temporary folder.
/// </summary>
public sealed class MpvClipExporterTests : IDisposable
{
    private static readonly ClipRange s_range = new(5, 15);

    private readonly string _outputDirectory = Path.Combine(Path.GetTempPath(), "clipgoblin-export-" + Guid.NewGuid().ToString("N"));
    private readonly MpvClipExporter _exporter = new();
    private readonly MpvMediaTools _mediaTools = new();

    public void Dispose()
    {
        // CLIPGOBLIN_EXPORT_KEEP=1 keeps the clips for a closer look.
        bool keep = Environment.GetEnvironmentVariable("CLIPGOBLIN_EXPORT_KEEP") == "1";
        if (!keep && Directory.Exists(_outputDirectory))
        {
            Directory.Delete(_outputDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Lossless_keeps_every_audio_track()
    {
        string source = RequireSource();
        string output = OutputPath("lossless.mp4");
        var reports = new List<ExportProgress>();

        await _exporter.ExportAsync(Request(source, output, ExportPreset.Lossless, ClipAudio.AllTracks), new SynchronousProgress(reports.Add));

        MediaInfo clip = await _mediaTools.ProbeAsync(output);
        MediaInfo original = await _mediaTools.ProbeAsync(source);
        Assert.Equal(original.AudioTracks, clip.AudioTracks);
        Assert.Equal(original.Width, clip.Width);
        Assert.InRange(clip.DurationSeconds, s_range.DurationSeconds - 0.1, s_range.DurationSeconds + 2);
        Assert.Single(reports, report => report.Fraction == 1);
        Assert.Equal(1, reports[^1].Fraction);
        AssertNoPartialFiles();
    }

    [Fact]
    public async Task Lossless_single_track_keeps_one_audio_track()
    {
        string source = RequireSource();
        string output = OutputPath("single.mp4");
        MediaInfo original = await _mediaTools.ProbeAsync(source);
        Assert.SkipWhen(original.AudioTracks < 2, "The source has only one audio track.");

        await _exporter.ExportAsync(Request(source, output, ExportPreset.Lossless, ClipAudio.SingleTrack, audioTrackId: 2), null);

        MediaInfo clip = await _mediaTools.ProbeAsync(output);
        Assert.Equal(1, clip.AudioTracks);
    }

    [Fact]
    public async Task Lossless_works_for_other_containers()
    {
        string? extra = Environment.GetEnvironmentVariable("CLIPGOBLIN_EXPORT_EXTRA");
        Assert.SkipWhen(string.IsNullOrEmpty(extra), "Set CLIPGOBLIN_EXPORT_EXTRA to test more source files.");

        foreach (string source in extra!.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string output = OutputPath(Path.GetFileNameWithoutExtension(source) + " clip.mp4");
            var range = new ClipRange(1, 3);
            var request = new ExportRequest(source, range, output, ExportPreset.Lossless, ClipAudio.AllTracks, null);

            await _exporter.ExportAsync(request, null);

            MediaInfo clip = await _mediaTools.ProbeAsync(output);
            Assert.True(clip.DurationSeconds > 1, $"{source} gave a {clip.DurationSeconds} s clip");
        }
    }

    [Fact]
    public async Task Encoding_mixes_audio_and_scales_down()
    {
        string source = RequireSource();
        await RequireEncoderAsync(ExportPreset.YouTube1080p60);
        string output = OutputPath("youtube.mp4");

        await _exporter.ExportAsync(Request(source, output, ExportPreset.YouTube1080p60, ClipAudio.Mixed), null);

        MediaInfo clip = await _mediaTools.ProbeAsync(output);
        Assert.Equal(1, clip.AudioTracks);
        Assert.InRange(clip.Height, 1, 1080);
        Assert.Equal(s_range.DurationSeconds, clip.DurationSeconds, tolerance: 0.2);
    }

    [Fact]
    public async Task Size_limited_preset_stays_under_the_limit()
    {
        string source = RequireSource();
        await RequireEncoderAsync(ExportPreset.Discord10MB);
        string output = OutputPath("discord.mp4");

        await _exporter.ExportAsync(Request(source, output, ExportPreset.Discord10MB, ClipAudio.Mixed), null);

        Assert.InRange(new FileInfo(output).Length, 1, ExportPreset.Discord10MB.TargetSizeBytes!.Value);
    }

    [Fact]
    public async Task Software_encoder_works_without_a_gpu_encoder()
    {
        string source = RequireSource();
        var softwareOnly = new MpvClipExporter(new ExportCapabilities(HardwareH264: false, SoftwareH264: true));
        string output = OutputPath("media-foundation.mp4");

        await softwareOnly.ExportAsync(Request(source, output, ExportPreset.Discord10MB, ClipAudio.Mixed), null);

        MediaInfo clip = await _mediaTools.ProbeAsync(output);
        Assert.Equal("h264", clip.VideoCodec);
        Assert.InRange(clip.Height, 1, 720);
        Assert.InRange(new FileInfo(output).Length, 1, ExportPreset.Discord10MB.TargetSizeBytes!.Value);
    }

    [Fact]
    public async Task Capabilities_find_at_least_the_software_encoder()
    {
        RequireSource();

        ExportCapabilities capabilities = await _exporter.GetCapabilitiesAsync();

        Assert.True(capabilities.SoftwareH264);
        TestContext.Current.SendDiagnosticMessage($"Capabilities: {capabilities}");
    }

    [Fact]
    public async Task Cancelled_export_leaves_no_file()
    {
        string source = RequireSource();
        await RequireEncoderAsync(ExportPreset.YouTube1080p60);
        string output = OutputPath("cancelled.mp4");
        using var cancellation = new CancellationTokenSource();
        var progress = new SynchronousProgress(_ => cancellation.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _exporter.ExportAsync(Request(source, output, ExportPreset.YouTube1080p60, ClipAudio.Mixed), progress, cancellation.Token));

        Assert.False(File.Exists(output));
        AssertNoPartialFiles();
    }

    [Fact]
    public async Task Lossless_start_is_the_keyframe_at_or_before_the_mark()
    {
        string source = RequireSource();

        double start = await _exporter.GetLosslessStartAsync(source, 5.5);

        Assert.InRange(start, 0, 5.5);
    }

    [Fact]
    public async Task Lossless_clip_starts_at_the_reported_keyframe()
    {
        string source = RequireSource();
        string output = OutputPath("between-keyframes.mp4");
        var range = new ClipRange(5.5, 15);
        double keyframe = await _exporter.GetLosslessStartAsync(source, range.StartSeconds);

        await _exporter.ExportAsync(new ExportRequest(source, range, output, ExportPreset.Lossless, ClipAudio.AllTracks, null), null);

        // The out-mark is exact, so the clip runs from the keyframe to the end of the range. Audio
        // packets may start a little before the keyframe, which can add a few hundred milliseconds.
        MediaInfo clip = await _mediaTools.ProbeAsync(output);
        Assert.Equal(range.EndSeconds - keyframe, clip.DurationSeconds, tolerance: 0.3);
        TestContext.Current.SendDiagnosticMessage($"Mark 5.5 s -> keyframe {keyframe} s, clip {clip.DurationSeconds} s");
    }

    [Fact]
    public async Task Lossless_clip_ends_at_the_out_mark_between_keyframes()
    {
        string source = RequireSource();
        string output = OutputPath("exact-end.mp4");
        var range = new ClipRange(4.2, 7.5);
        double keyframe = await _exporter.GetLosslessStartAsync(source, range.StartSeconds);

        await _exporter.ExportAsync(new ExportRequest(source, range, output, ExportPreset.Lossless, ClipAudio.AllTracks, null), null);

        // Without trimming, the video would run on to the keyframe after 7.5 s.
        MediaInfo clip = await _mediaTools.ProbeAsync(output);
        Assert.Equal(range.EndSeconds - keyframe, clip.DurationSeconds, tolerance: 0.1);
    }

    [Fact]
    public async Task Invalid_request_is_rejected_before_any_work()
    {
        string source = RequireSource();
        string output = OutputPath("invalid.mp4");

        await Assert.ThrowsAsync<ArgumentException>(
            () => _exporter.ExportAsync(Request(source, output, ExportPreset.Lossless, ClipAudio.Mixed), null));
        Assert.False(Directory.Exists(_outputDirectory));
    }

    private static string RequireSource()
    {
        string? source = Environment.GetEnvironmentVariable("CLIPGOBLIN_EXPORT_SOURCE");
        Assert.SkipWhen(string.IsNullOrEmpty(source), "Set CLIPGOBLIN_EXPORT_SOURCE to a recording with two audio tracks.");
        return source!;
    }

    private static ExportRequest Request(string source, string output, ExportPreset preset, ClipAudio audio, int? audioTrackId = null)
    {
        return new ExportRequest(source, s_range, output, preset, audio, audioTrackId);
    }

    private async Task RequireEncoderAsync(ExportPreset preset)
    {
        ExportCapabilities capabilities = await _exporter.GetCapabilitiesAsync();
        Assert.SkipUnless(capabilities.Supports(preset), "No H.264 encoder available.");
    }

    private string OutputPath(string fileName)
    {
        return Path.Combine(_outputDirectory, "Clips", fileName);
    }

    private void AssertNoPartialFiles()
    {
        string clipsFolder = Path.Combine(_outputDirectory, "Clips");
        Assert.Empty(Directory.Exists(clipsFolder) ? Directory.GetFiles(clipsFolder, "*.partial.mp4") : []);
    }

    /// <summary>Unlike <see cref="Progress{T}"/>, reports on the calling thread, so the test sees every report.</summary>
    private sealed class SynchronousProgress(Action<ExportProgress> report) : IProgress<ExportProgress>
    {
        public void Report(ExportProgress value) => report(value);
    }
}
