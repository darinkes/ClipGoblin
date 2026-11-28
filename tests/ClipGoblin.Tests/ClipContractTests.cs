using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Export;

namespace ClipGoblin.Tests;

public class ClipRangeTests
{
    [Fact]
    public void Valid_range_has_a_duration()
    {
        var range = new ClipRange(10, 25.5);

        Assert.Equal(15.5, range.DurationSeconds, 6);
    }

    [Theory]
    [InlineData(5, 5, "The end must be after the start.")]
    [InlineData(10, 5, "The end must be after the start.")]
    [InlineData(-1, 5, "The start must not be before the beginning of the recording.")]
    [InlineData(double.NaN, 5, "Start and end must be set.")]
    public void Invalid_marks_are_explained_without_throwing(double start, double end, string expectedError)
    {
        bool created = ClipRange.TryCreate(start, end, out ClipRange? range, out string? error);

        Assert.False(created);
        Assert.Null(range);
        Assert.Equal(expectedError, error);
    }

    [Fact]
    public void Constructor_rejects_invalid_marks()
    {
        Assert.Throws<ArgumentException>(() => new ClipRange(10, 5));
    }
}

public class ExportPresetTests
{
    [Fact]
    public void Lossless_keeps_tracks_but_cannot_mix_them()
    {
        Assert.Equal([ClipAudio.AllTracks, ClipAudio.SingleTrack], ExportPreset.Lossless.SupportedAudio);
    }

    [Fact]
    public void Encoding_presets_mix_or_pick_one_track()
    {
        Assert.Equal([ClipAudio.Mixed, ClipAudio.SingleTrack], ExportPreset.YouTube1080p60.SupportedAudio);
        Assert.Equal([ClipAudio.Mixed, ClipAudio.SingleTrack], ExportPreset.Discord10MB.SupportedAudio);
    }

    [Fact]
    public void Preset_ids_are_unique()
    {
        Assert.Equal(ExportPreset.All.Count, ExportPreset.All.Select(preset => preset.Id).Distinct().Count());
    }
}

public class ExportRequestTests
{
    private static readonly ClipRange s_range = new(10, 20);

    [Fact]
    public void Valid_request_has_no_error()
    {
        var request = new ExportRequest(@"C:\Videos\a.mp4", s_range, @"C:\Videos\Clips\a clip.mp4", ExportPreset.Lossless, ClipAudio.AllTracks, null);

        Assert.Null(request.Validate());
    }

    [Fact]
    public void Lossless_cannot_mix_audio()
    {
        var request = new ExportRequest(@"C:\Videos\a.mp4", s_range, @"C:\Videos\b.mp4", ExportPreset.Lossless, ClipAudio.Mixed, null);

        Assert.NotNull(request.Validate());
    }

    [Fact]
    public void Single_track_needs_a_track()
    {
        var request = new ExportRequest(@"C:\Videos\a.mp4", s_range, @"C:\Videos\b.mp4", ExportPreset.Lossless, ClipAudio.SingleTrack, null);

        Assert.Equal("Choose the audio track to keep.", request.Validate());
    }

    [Fact]
    public void Clip_cannot_overwrite_its_source()
    {
        var request = new ExportRequest(@"C:\Videos\a.mp4", s_range, @"c:\videos\A.MP4", ExportPreset.Lossless, ClipAudio.AllTracks, null);

        Assert.NotNull(request.Validate());
    }
}

public class ClipBitrateTests
{
    [Fact]
    public void Thirty_seconds_fit_into_ten_megabytes()
    {
        // 10 MB * 8 * 0.88 / 30 s = 2346.7 kbit/s in total, minus 96 kbit/s audio.
        int? videoKbps = ClipBitrate.VideoKbpsForTargetSize(10_000_000, 30, 96);

        Assert.Equal(2250, videoKbps);
    }

    [Fact]
    public void Too_long_for_the_size_gives_null()
    {
        int? videoKbps = ClipBitrate.VideoKbpsForTargetSize(10_000_000, 600, 96);

        Assert.Null(videoKbps);
    }

    [Fact]
    public void Max_duration_is_where_the_bitrate_hits_the_minimum()
    {
        double maxSeconds = ClipBitrate.MaxDurationSeconds(10_000_000, 96);

        Assert.NotNull(ClipBitrate.VideoKbpsForTargetSize(10_000_000, maxSeconds - 1, 96));
        Assert.Null(ClipBitrate.VideoKbpsForTargetSize(10_000_000, maxSeconds + 1, 96));
    }

    [Fact]
    public void Short_size_limited_clip_keeps_the_quality_bitrate()
    {
        int? videoKbps = ClipBitrate.EffectiveVideoKbps(ExportPreset.Discord10MB, 3.3);

        Assert.Equal(ExportPreset.Discord10MB.VideoBitrateKbps, videoKbps);
    }

    [Fact]
    public void Long_size_limited_clip_drops_below_the_quality_bitrate()
    {
        int? videoKbps = ClipBitrate.EffectiveVideoKbps(ExportPreset.Discord10MB, 60);

        Assert.Equal(ClipBitrate.VideoKbpsForTargetSize(10_000_000, 60, 96), videoKbps);
        Assert.True(videoKbps < ExportPreset.Discord10MB.VideoBitrateKbps);
    }

    [Fact]
    public void Preset_without_a_size_limit_uses_its_bitrate()
    {
        Assert.Equal(12_000, ClipBitrate.EffectiveVideoKbps(ExportPreset.YouTube1080p60, 600));
    }

    [Fact]
    public void Size_estimate_follows_the_effective_bitrate()
    {
        // (4000 + 96) kbit/s * 10 s / 8 * 1.03 = 5,273,600 bytes.
        Assert.Equal(5_273_600, ClipBitrate.EstimatedSizeBytes(ExportPreset.Discord10MB, 10));
        Assert.Null(ClipBitrate.EstimatedSizeBytes(ExportPreset.Lossless, 10));
        Assert.Null(ClipBitrate.EstimatedSizeBytes(ExportPreset.Discord10MB, 3600));
    }

    [Fact]
    public void Size_limited_estimate_stays_under_the_limit()
    {
        long? estimate = ClipBitrate.EstimatedSizeBytes(ExportPreset.Discord10MB, 120);

        Assert.InRange(estimate!.Value, 1, ExportPreset.Discord10MB.TargetSizeBytes!.Value);
    }
}

public class ClipNamingTests
{
    private static readonly ClipRange s_range = new(10.7, 125);

    [Fact]
    public void Nvidia_style_name_with_game_and_date()
    {
        Recording recording = CreateRecording(@"C:\Videos\Battlefield V\Battlefield V 2020.03.08 - 18.05.34.49.DVR.mp4", "Battlefield V");

        string name = ClipNaming.DefaultFileName(recording, s_range);

        Assert.Equal("Battlefield V 2020.03.08 - 18.05.34.00.Clip 0m10s-2m05s", name);
    }

    [Fact]
    public void Clip_name_parses_back_to_game_and_date()
    {
        Recording recording = CreateRecording(@"C:\Videos\Battlefield V\Battlefield V 2020.03.08 - 18.05.34.49.DVR.mp4", "Battlefield V");

        ParsedRecordingName parsed = RecordingNameParser.Parse(ClipNaming.DefaultFileName(recording, s_range));

        Assert.Equal("Battlefield V", parsed.Game);
        Assert.Equal(recording.RecordedAt, parsed.RecordedAt);
    }

    [Fact]
    public void Recordings_without_a_game_keep_their_file_name()
    {
        Recording recording = CreateRecording(@"C:\Videos\2020-04-03 15-41-48.flv", LibraryScanner.UnknownGame);

        string name = ClipNaming.DefaultFileName(recording, s_range);

        Assert.Equal("2020-04-03 15-41-48 Clip 0m10s-2m05s", name);
    }

    [Fact]
    public void Output_goes_to_a_clips_folder_and_is_numbered_when_taken()
    {
        Recording recording = CreateRecording(@"C:\Videos\Fortnite\Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4", "Fortnite");
        const string Taken = @"C:\Videos\Fortnite\Clips\Fortnite 2023.04.05 - 17.17.39.00.Clip 0m10s-2m05s.mp4";
        const string AlsoTaken = @"C:\Videos\Fortnite\Clips\Fortnite 2023.04.05 - 17.17.39.00.Clip 0m10s-2m05s (2).mp4";

        string path = ClipNaming.DefaultOutputPath(recording, s_range, candidate => candidate is Taken or AlsoTaken);

        Assert.Equal(@"C:\Videos\Fortnite\Clips\Fortnite 2023.04.05 - 17.17.39.00.Clip 0m10s-2m05s (3).mp4", path);
    }

    [Fact]
    public void A_clip_cut_from_a_clip_stays_in_the_same_clips_folder()
    {
        Recording clip = CreateRecording(@"C:\Videos\Fortnite\Clips\Fortnite 2023.04.05 - 17.17.39.00.Clip 0m10s-2m05s.mp4", "Fortnite");

        string path = ClipNaming.DefaultOutputPath(clip, s_range, _ => false);

        Assert.Equal(@"C:\Videos\Fortnite\Clips", Path.GetDirectoryName(path));
    }

    private static Recording CreateRecording(string path, string game)
    {
        ParsedRecordingName parsed = RecordingNameParser.Parse(Path.GetFileNameWithoutExtension(path));
        DateTime recordedAt = parsed.RecordedAt ?? new DateTime(2020, 4, 3, 15, 41, 48, DateTimeKind.Local);
        return new Recording(path, game, recordedAt, 1000, DateTime.UtcNow, parsed.Kind, parsed.Label);
    }
}

public class ExportCapabilitiesTests
{
    [Fact]
    public void Lossless_works_without_any_encoder()
    {
        var capabilities = new ExportCapabilities(HardwareH264: false, SoftwareH264: false);

        Assert.True(capabilities.Supports(ExportPreset.Lossless));
        Assert.False(capabilities.Supports(ExportPreset.YouTube1080p60));
    }

    [Fact]
    public void Software_encoding_works_but_is_marked_slow()
    {
        var capabilities = new ExportCapabilities(HardwareH264: false, SoftwareH264: true);

        Assert.True(capabilities.Supports(ExportPreset.Discord10MB));
        Assert.True(capabilities.IsSlow(ExportPreset.Discord10MB));
        Assert.False(capabilities.IsSlow(ExportPreset.Lossless));
    }

    [Fact]
    public void Nvenc_is_not_slow()
    {
        var capabilities = new ExportCapabilities(HardwareH264: true, SoftwareH264: true);

        Assert.False(capabilities.IsSlow(ExportPreset.YouTube1080p60));
    }
}
