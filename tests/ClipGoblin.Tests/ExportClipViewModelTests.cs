using ClipGoblin.App.ViewModels;
using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Export;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class ExportClipViewModelTests
{
    private readonly FakeClipExporter _exporter = new();
    private readonly HashSet<string> _existingFiles = new(StringComparer.OrdinalIgnoreCase);

    [Fact]
    public async Task Suggests_a_clip_file_next_to_the_recording()
    {
        // Arrange and act
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(10, 20));

        // Assert
        Assert.Equal(
            @"C:\clips\Battlefield V\Clips\Battlefield V 2025.03.16 - 12.01.44.00.Clip 0m10s-0m20s.mp4",
            dialog.OutputPath);
        Assert.Equal("Lossless (original quality)", dialog.SelectedPreset?.Name);
        Assert.Null(dialog.ValidationError);
    }

    [Fact]
    public async Task Discord_preset_is_unavailable_for_long_clips_and_says_how_long_is_ok()
    {
        // Arrange and act: 10 minutes can't fit into 10 MB at a watchable bitrate.
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 600));

        // Assert
        PresetOption discord = dialog.Presets.Single(option => option.Preset == ExportPreset.Discord10MB);
        Assert.False(discord.IsAvailable);
        Assert.Contains("keep it under", discord.Hint);
    }

    [Fact]
    public async Task Without_any_encoder_only_lossless_is_offered()
    {
        // Arrange
        _exporter.Capabilities = new ExportCapabilities(HardwareH264: false, SoftwareH264: false);

        // Act
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10));

        // Assert
        Assert.Equal([true, false, false], dialog.Presets.Select(option => option.IsAvailable));
    }

    [Fact]
    public async Task Software_encoding_is_offered_with_a_slow_hint()
    {
        // Arrange
        _exporter.Capabilities = new ExportCapabilities(HardwareH264: false, SoftwareH264: true);

        // Act
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10));

        // Assert
        PresetOption youTube = dialog.Presets.Single(option => option.Preset == ExportPreset.YouTube1080p60);
        Assert.True(youTube.IsAvailable);
        Assert.StartsWith("Uses the Windows encoder (slower)", youTube.Hint);
    }

    [Fact]
    public async Task Audio_choices_follow_the_preset_for_two_tracks()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10), new ClipAudioTrack(1, "Game"), new ClipAudioTrack(2, "Mic"));

        // Act
        List<string> lossless = [.. dialog.AudioChoices.Select(choice => choice.Name)];
        dialog.SelectedPreset = dialog.Presets.Single(option => option.Preset == ExportPreset.YouTube1080p60);
        List<string> encoded = [.. dialog.AudioChoices.Select(choice => choice.Name)];

        // Assert
        Assert.Equal(["All tracks, kept separate", "Only Game", "Only Mic"], lossless);
        Assert.Equal(["All tracks mixed", "Only Game", "Only Mic"], encoded);
        Assert.Equal(ClipAudio.Mixed, dialog.SelectedAudio?.Audio);
    }

    [Fact]
    public async Task Single_track_needs_no_audio_choice_and_encodes_that_track()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10), new ClipAudioTrack(1, "Track 1"));

        // Act
        dialog.SelectedPreset = dialog.Presets.Single(option => option.Preset == ExportPreset.YouTube1080p60);

        // Assert
        AudioChoice only = Assert.Single(dialog.AudioChoices);
        Assert.Equal(new AudioChoice("Original audio", ClipAudio.SingleTrack, 1), only);
        Assert.Null(dialog.ValidationError);
    }

    [Fact]
    public async Task Existing_target_file_blocks_the_export()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10));

        // Act
        _existingFiles.Add(@"C:\clips\taken.mp4");
        dialog.OutputPath = @"C:\clips\taken.mp4";

        // Assert
        Assert.Equal("A file with this name already exists.", dialog.ValidationError);
        Assert.False(dialog.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Lossless_shows_where_the_clip_really_starts()
    {
        // Arrange
        _exporter.LosslessStart = start => Math.Floor(start);

        // Act
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(12.6, 20));

        // Assert
        Assert.Equal("Lossless clips start at a keyframe: this one starts at 0:12.0.", dialog.KeyframeHint);
    }

    [Fact]
    public async Task File_name_can_be_edited_on_its_own_and_is_checked()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(10, 20));
        string folder = dialog.OutputFolder;

        // Act
        dialog.OutputFileName = "Best clutch ever.mp4";
        string renamed = dialog.OutputPath;
        dialog.OutputFileName = "what?.mp4";

        // Assert
        Assert.Equal(Path.Combine(folder, "Best clutch ever.mp4"), renamed);
        Assert.Equal("The file name contains characters that aren't allowed.", dialog.ValidationError);
    }

    [Fact]
    public async Task Lossless_needs_no_hint_when_the_in_mark_is_on_a_keyframe()
    {
        // Arrange: the fake keeps the start exactly where it is.

        // Act
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(12, 20));

        // Assert
        Assert.Null(dialog.KeyframeHint);
    }

    [Fact]
    public async Task Export_sends_the_chosen_settings_and_reports_success()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(10, 20), new ClipAudioTrack(1, "Game"), new ClipAudioTrack(2, "Mic"));
        dialog.SelectedPreset = dialog.Presets.Single(option => option.Preset == ExportPreset.YouTube1080p60);
        dialog.SelectedAudio = dialog.AudioChoices.Single(choice => choice.Name == "Only Mic");
        string? exportedPath = null;
        dialog.Exported += path => exportedPath = path;

        // Act
        Task export = dialog.ExportCommand.ExecuteAsync(null);
        bool busyWhileRunning = dialog.IsBusy;
        _exporter.Complete();
        await export;

        // Assert
        Assert.True(busyWhileRunning);
        Assert.Equal(ExportState.Done, dialog.State);
        Assert.Equal(dialog.OutputPath, exportedPath);
        Assert.Equal(ExportPreset.YouTube1080p60, _exporter.LastRequest?.Preset);
        Assert.Equal(ClipAudio.SingleTrack, _exporter.LastRequest?.Audio);
        Assert.Equal(2, _exporter.LastRequest?.AudioTrackId);
        Assert.False(dialog.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Cancelling_reports_that_nothing_was_saved()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10));
        Task export = dialog.ExportCommand.ExecuteAsync(null);

        // Act
        dialog.ExportCancelCommand.Execute(null);
        await export;

        // Assert
        Assert.Equal(ExportState.Cancelled, dialog.State);
        Assert.Contains("Nothing was saved", dialog.StatusText);
        Assert.True(dialog.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Failure_shows_the_reason_and_allows_a_retry()
    {
        // Arrange
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10));
        Task export = dialog.ExportCommand.ExecuteAsync(null);

        // Act
        _exporter.Fail("The streams don't fit into MP4.");
        await export;

        // Assert
        Assert.Equal(ExportState.Failed, dialog.State);
        Assert.Equal("Export failed: The streams don't fit into MP4.", dialog.StatusText);
        Assert.True(dialog.ExportCommand.CanExecute(null));
    }

    [Fact]
    public async Task Size_estimate_matches_the_preset()
    {
        // Arrange: a 100 MB recording of 100 s, so lossless costs about 1 MB per second.
        ExportClipViewModel dialog = await CreateDialogAsync(new ClipRange(0, 10));

        // Act
        string lossless = dialog.SizeEstimateText;
        dialog.SelectedPreset = dialog.Presets.Single(option => option.Preset == ExportPreset.Discord10MB);
        string discord = dialog.SizeEstimateText;

        // Assert: a short Discord clip uses the preset's quality bitrate, not the whole 10 MB.
        long expectedDiscord = ClipBitrate.EstimatedSizeBytes(ExportPreset.Discord10MB, 10)!.Value;
        Assert.True(expectedDiscord < 10_000_000);
        Assert.Equal($"about {App.Services.Format.Size(expectedDiscord)}", discord);
        Assert.Equal($"about {App.Services.Format.Size(10_000_000)}", lossless);
    }

    private async Task<ExportClipViewModel> CreateDialogAsync(ClipRange range, params ClipAudioTrack[] tracks)
    {
        var recording = new RecordingViewModel(new Recording(
            Path: @"C:\clips\Battlefield V\Battlefield V 2025.03.16 - 12.01.44.05.DVR.mp4",
            Game: "Battlefield V",
            RecordedAt: new DateTime(2025, 3, 16, 12, 1, 44, DateTimeKind.Local),
            SizeBytes: 100_000_000,
            ModifiedUtc: new DateTime(2025, 3, 16, 11, 2, 0, DateTimeKind.Utc),
            Kind: RecordingKind.InstantReplay,
            Label: null))
        {
            Info = new MediaInfo(100, 2560, 1440, 60, "h264", tracks.Length),
        };

        var dialog = new ExportClipViewModel(_exporter, recording, range, tracks, _existingFiles.Contains);
        await dialog.InitializeAsync();
        return dialog;
    }
}
