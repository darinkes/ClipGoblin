using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Library;
using ClipGoblin.Media;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class PlayerViewModelTests
{
    private readonly FakeMediaPlayer _player = new();
    private readonly AppSettings _settings = new();

    [Fact]
    public void Open_loads_the_chosen_recording()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        List<RecordingViewModel> playlist = CreatePlaylist("a.mp4", "b.mp4", "c.mp4");

        // Act
        viewModel.Open(playlist, 1);

        // Assert
        Assert.Equal(@"C:\clips\b.mp4", _player.LoadedPath);
        Assert.Equal("2 / 3", viewModel.PlaylistText);
    }

    [Fact]
    public void Next_and_previous_walk_the_playlist_and_stop_at_its_ends()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        viewModel.Open(CreatePlaylist("a.mp4", "b.mp4"), 0);

        // Act
        bool canGoBackAtStart = viewModel.PreviousCommand.CanExecute(null);
        viewModel.NextCommand.Execute(null);
        bool canGoOnAtEnd = viewModel.NextCommand.CanExecute(null);

        // Assert
        Assert.False(canGoBackAtStart);
        Assert.False(canGoOnAtEnd);
        Assert.Equal(@"C:\clips\b.mp4", _player.LoadedPath);
        Assert.True(viewModel.PreviousCommand.CanExecute(null));
    }

    [Fact]
    public void Volume_is_restored_from_settings_and_saved_back()
    {
        // Arrange
        _settings.Volume = 40;
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        viewModel.VolumeUpCommand.Execute(null);

        // Assert
        Assert.Equal(45, viewModel.Volume);
        Assert.Equal(45, _player.Volume);
        Assert.Equal(45, _settings.Volume);
    }

    [Fact]
    public void Volume_stays_between_0_and_100()
    {
        // Arrange
        _settings.Volume = 98;
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        viewModel.VolumeUpCommand.Execute(null);
        double afterUp = viewModel.Volume;
        viewModel.Volume = 3;
        viewModel.VolumeDownCommand.Execute(null);

        // Assert
        Assert.Equal(100, afterUp);
        Assert.Equal(0, viewModel.Volume);
    }

    [Fact]
    public void Changing_the_volume_unmutes()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        viewModel.ToggleMuteCommand.Execute(null);

        // Act
        viewModel.VolumeDownCommand.Execute(null);

        // Assert
        Assert.False(viewModel.IsMuted);
        Assert.False(_player.Muted);
    }

    [Fact]
    public void Speed_steps_through_presets_and_stops_at_the_limits()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        viewModel.FasterCommand.Execute(null);
        double oneStepFaster = viewModel.Speed;
        for (int i = 0; i < 10; i++)
        {
            viewModel.FasterCommand.Execute(null);
        }

        double fastest = viewModel.Speed;
        viewModel.ResetSpeedCommand.Execute(null);
        viewModel.SlowerCommand.Execute(null);

        // Assert
        Assert.Equal(1.25, oneStepFaster);
        Assert.Equal(2, fastest);
        Assert.Equal(0.75, viewModel.Speed);
        Assert.Equal(0.75, _player.Speed);
    }

    [Fact]
    public void Play_at_the_end_starts_again_from_the_beginning()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        _player.RaisePausedChanged(true);
        _player.IsAtEnd = true;

        // Act
        viewModel.TogglePauseCommand.Execute(null);

        // Assert
        Assert.Equal([0], _player.AbsoluteSeeks);
        Assert.Equal(1, _player.TogglePauseCount);
    }

    [Fact]
    public void Play_before_the_end_continues_where_it_paused()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        _player.RaisePausedChanged(true);

        // Act
        viewModel.TogglePauseCommand.Execute(null);

        // Assert
        Assert.Empty(_player.AbsoluteSeeks);
        Assert.Equal(1, _player.TogglePauseCount);
    }

    [Fact]
    public void Single_audio_track_shows_no_track_picker()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        _player.RaiseAudioTracksChanged(new AudioTrack(1, null, null, "aac"));

        // Assert
        Assert.False(viewModel.HasMultipleAudioTracks);
    }

    [Fact]
    public void Two_audio_tracks_play_all_tracks_by_default_and_offer_each_track()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        _player.RaiseAudioTracksChanged(new AudioTrack(1, "Game", null, "aac"), new AudioTrack(2, "Mic", "ger", "aac"));

        // Assert
        Assert.True(viewModel.HasMultipleAudioTracks);
        Assert.Equal(["All tracks", "Game", "Mic (ger)"], viewModel.AudioTracks.Select(option => option.Name));
        Assert.Equal("All tracks", viewModel.SelectedAudioTrack?.Name);
        Assert.Equal([1, 2], _player.MixedAudioTracks);
    }

    [Fact]
    public void Choosing_a_track_plays_only_that_track_and_all_tracks_mixes_them_again()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        _player.RaiseAudioTracksChanged(new AudioTrack(1, null, null, "aac"), new AudioTrack(2, null, null, "aac"));

        // Act
        viewModel.SelectedAudioTrack = viewModel.AudioTracks[2];
        int? selected = _player.SelectedAudioTrack;
        viewModel.SelectedAudioTrack = viewModel.AudioTracks[0];

        // Assert
        Assert.Equal(2, selected);
        Assert.Equal([1, 2], _player.MixedAudioTracks);
    }

    [Fact]
    public void Picking_a_speed_from_the_list_changes_the_playback_speed()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        string normalSpeed = viewModel.SelectedSpeed.Text;

        // Act
        viewModel.SelectedSpeed = viewModel.SpeedOptions.Single(option => option.Value == 1.5);
        viewModel.SlowerCommand.Execute(null);

        // Assert
        Assert.Equal("1×", normalSpeed);
        Assert.Equal(1.25, _player.Speed);
        Assert.Equal("1.25×", viewModel.SelectedSpeed.Text);
    }

    [Fact]
    public void Escape_closes_help_then_full_screen_then_the_player()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.ToggleFullScreenCommand.Execute(null);
        viewModel.ToggleHelpCommand.Execute(null);

        // Act and assert, one Escape at a time.
        viewModel.EscapeCommand.Execute(null);
        Assert.False(viewModel.IsHelpVisible);
        Assert.True(viewModel.IsFullScreen);

        viewModel.EscapeCommand.Execute(null);
        Assert.False(viewModel.IsFullScreen);
        Assert.False(closed);

        viewModel.EscapeCommand.Execute(null);
        Assert.True(closed);
        Assert.True(_player.IsStopped);
    }

    [Fact]
    public void Position_updates_from_the_player_do_not_seek_back()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        _player.RaisePositionChanged(12.5);

        // Assert
        Assert.Equal(12.5, viewModel.Position);
        Assert.Empty(_player.AbsoluteSeeks);
    }

    [Fact]
    public void Opening_another_recording_resets_the_timeline_without_seeking()
    {
        // Arrange: the first recording played for a while, then the user went back to the library.
        PlayerViewModel viewModel = CreateViewModel();
        List<RecordingViewModel> playlist = CreatePlaylist("a.mp4", "b.mp4");
        viewModel.Open(playlist, 0);
        _player.RaisePositionChanged(8);
        viewModel.CloseCommand.Execute(null);

        // Act
        viewModel.Open(playlist, 1);

        // Assert: a seek here would hit a stopped player (this crashed the app).
        Assert.Equal(0, viewModel.Position);
        Assert.Empty(_player.AbsoluteSeeks);
        Assert.Equal(@"C:\clips\b.mp4", _player.LoadedPath);
    }

    [Fact]
    public void Measured_length_wins_over_mpvs_later_estimate()
    {
        // Arrange: a lossless clip that plays 3.99 s; its video track carries frames up to 4.42 s that the
        // edit list cuts off, and mpv raises its estimate once it has read them.
        PlayerViewModel viewModel = CreateViewModel();
        List<RecordingViewModel> playlist = CreatePlaylist("clip.mp4");
        playlist[0].Info = new MediaInfo(3.989, 2560, 1440, 60, "h264", 1);
        viewModel.Open(playlist, 0);

        // Act
        _player.RaiseDurationChanged(3.989);
        _player.RaiseDurationChanged(4.424);

        // Assert
        Assert.Equal(3.989, viewModel.Duration);
    }

    [Fact]
    public void Mpv_gives_the_length_of_a_recording_not_measured_yet()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        viewModel.Open(CreatePlaylist("new.mp4"), 0);

        // Act
        _player.RaiseDurationChanged(12.5);

        // Assert
        Assert.Equal(12.5, viewModel.Duration);
    }

    [Fact]
    public void Export_needs_marks_and_hands_over_range_and_single_tracks()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        viewModel.Open(CreatePlaylist("a.mp4"), 0);
        _player.RaiseDurationChanged(30);
        _player.RaiseAudioTracksChanged(new AudioTrack(1, "Game", null, "aac"), new AudioTrack(2, "Mic", null, "aac"));
        ClipRange? exportedRange = null;
        IReadOnlyList<ClipAudioTrack>? exportedTracks = null;
        viewModel.ExportClipRequested += (_, range, tracks) => (exportedRange, exportedTracks) = (range, tracks);
        bool canExportWithoutMarks = viewModel.ExportClipCommand.CanExecute(null);

        // Act
        _player.RaisePositionChanged(5);
        viewModel.Marks.SetInCommand.Execute(null);
        _player.RaisePositionChanged(12);
        viewModel.Marks.SetOutCommand.Execute(null);
        viewModel.ExportClipCommand.Execute(null);

        // Assert
        Assert.False(canExportWithoutMarks);
        Assert.Equal(new ClipRange(5, 12), exportedRange);
        Assert.Equal([new ClipAudioTrack(1, "Game"), new ClipAudioTrack(2, "Mic")], exportedTracks);
    }

    [Fact]
    public void Opening_another_recording_clears_the_clip_marks()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();
        List<RecordingViewModel> playlist = CreatePlaylist("a.mp4", "b.mp4");
        viewModel.Open(playlist, 0);
        _player.RaisePositionChanged(4);
        viewModel.Marks.SetInCommand.Execute(null);

        // Act
        viewModel.NextCommand.Execute(null);

        // Assert
        Assert.False(viewModel.Marks.HasMarks);
    }

    [Fact]
    public void Moving_the_timeline_seeks()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        viewModel.Position = 7;

        // Assert
        Assert.Equal([7.0], _player.AbsoluteSeeks);
    }

    [Fact]
    public void Playback_errors_are_shown()
    {
        // Arrange
        PlayerViewModel viewModel = CreateViewModel();

        // Act
        _player.RaisePlaybackEnded("unrecognized file format");

        // Assert
        Assert.Equal("Playback error: unrecognized file format", viewModel.ErrorText);
    }

    private PlayerViewModel CreateViewModel()
    {
        return new PlayerViewModel(_player, _settings);
    }

    private static List<RecordingViewModel> CreatePlaylist(params string[] fileNames)
    {
        return [.. fileNames.Select(name => new RecordingViewModel(CreateRecording(name)))];
    }

    private static Recording CreateRecording(string fileName)
    {
        return new Recording(
            Path: Path.Combine(@"C:\clips", fileName),
            Game: "Game",
            RecordedAt: new DateTime(2025, 1, 1, 12, 0, 0, DateTimeKind.Local),
            SizeBytes: 100,
            ModifiedUtc: new DateTime(2025, 1, 1, 11, 0, 0, DateTimeKind.Utc),
            Kind: RecordingKind.InstantReplay,
            Label: null);
    }
}
