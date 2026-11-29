using System.Collections.ObjectModel;
using System.Globalization;
using ClipGoblin.App.Resources;
using ClipGoblin.App.Services;
using ClipGoblin.Core;
using ClipGoblin.Core.Clips;
using ClipGoblin.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>One entry in the audio track picker: a single track, or all tracks mixed.</summary>
public sealed record AudioTrackOption(string Name, IReadOnlyList<int> TrackIds)
{
    public bool IsMix => TrackIds.Count > 1;
}

/// <summary>One entry in the playback speed picker, e.g. "1.5×", with the decimal separator of the Windows region.</summary>
public sealed record SpeedOption(double Value)
{
    public string Text => Value.ToString("0.##", CultureInfo.CurrentCulture) + "×";
}

/// <summary>
/// The player page: plays a recording, steps through the recordings it was opened from,
/// and controls volume, speed, audio tracks and full screen.
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private const double VolumeStep = 5;
    private const double SeekStepSeconds = 5;
    private const double LongSeekStepSeconds = 10;

    private static readonly SpeedOption[] s_speeds =
        [new(0.25), new(0.5), new(0.75), new(1), new(1.25), new(1.5), new(2)];

    private readonly AppSettings _settings;
    private IReadOnlyList<RecordingViewModel> _playlist = [];
    private bool _isPositionFromPlayer;
    private bool _isApplyingTrackList;

    public PlayerViewModel(IMediaPlayer player, AppSettings settings)
    {
        Player = player;
        _settings = settings;

        Player.PositionChanged += OnPlayerPositionChanged;
        Player.DurationChanged += OnPlayerDurationChanged;
        Player.PausedChanged += paused => IsPaused = paused;
        Player.AudioTracksChanged += OnAudioTracksChanged;
        Player.PlaybackEnded += OnPlaybackEnded;

        Volume = Math.Clamp(settings.Volume, 0, 100);
        IsMuted = settings.Muted;
        Speed = 1;
        Marks = new ClipMarksViewModel(() => Position, () => Duration);
        Marks.PropertyChanged += (_, _) => ExportClipCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Raised when the user wants to go back to the library.</summary>
    public event Action? CloseRequested;

    /// <summary>Raised when the user wants to export the marked clip of <see cref="Current"/>.</summary>
    public event Action<RecordingViewModel, ClipRange, IReadOnlyList<ClipAudioTrack>>? ExportClipRequested;

    public IMediaPlayer Player { get; }

    /// <summary>In and out marks for cutting a clip from the current recording.</summary>
    public ClipMarksViewModel Marks { get; }

    public ObservableCollection<AudioTrackOption> AudioTracks { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviousCommand), nameof(NextCommand))]
    public partial int PlaylistIndex { get; set; } = -1;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportClipCommand))]
    public partial RecordingViewModel? Current { get; set; }

    [ObservableProperty]
    public partial string? ErrorText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    public partial double Position { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    public partial double Duration { get; set; }

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    /// <summary>Volume in percent, 0 to 100.</summary>
    [ObservableProperty]
    public partial double Volume { get; set; }

    [ObservableProperty]
    public partial bool IsMuted { get; set; }

    /// <summary>Always one of <see cref="SpeedOptions"/>; the shortcuts step through them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedSpeed))]
    public partial double Speed { get; set; }

    public IReadOnlyList<SpeedOption> SpeedOptions => s_speeds;

    public SpeedOption SelectedSpeed
    {
        get => s_speeds.FirstOrDefault(option => option.Value == Speed) ?? new SpeedOption(Speed);
        set => Speed = value.Value;
    }

    [ObservableProperty]
    public partial AudioTrackOption? SelectedAudioTrack { get; set; }

    [ObservableProperty]
    public partial bool IsFullScreen { get; set; }

    [ObservableProperty]
    public partial bool IsHelpVisible { get; set; }

    public string Title => Current?.Title ?? "";

    public string PlaylistText => _playlist.Count > 1 ? $"{PlaylistIndex + 1} / {_playlist.Count}" : "";

    public string TimeText => $"{Format.Position(Position)} / {Format.Position(Duration)}";

    public bool HasMultipleAudioTracks => AudioTracks.Count > 1;

    /// <summary>Plays <paramref name="playlist"/>[<paramref name="index"/>]; Previous/Next walk the list.</summary>
    public void Open(IReadOnlyList<RecordingViewModel> playlist, int index)
    {
        _playlist = playlist;
        PlayIndex(index);
    }

    public void Dispose()
    {
        Player.Dispose();
    }

    [RelayCommand]
    private void Close()
    {
        IsFullScreen = false;
        IsHelpVisible = false;
        Player.Stop();
        CloseRequested?.Invoke();
    }

    /// <summary>Escape leaves full screen or the help first, and only then the player.</summary>
    [RelayCommand]
    private void Escape()
    {
        if (IsHelpVisible)
        {
            IsHelpVisible = false;
        }
        else if (IsFullScreen)
        {
            IsFullScreen = false;
        }
        else
        {
            Close();
        }
    }

    [RelayCommand(CanExecute = nameof(HasPrevious))]
    private void Previous()
    {
        PlayIndex(PlaylistIndex - 1);
    }

    [RelayCommand(CanExecute = nameof(HasNext))]
    private void Next()
    {
        PlayIndex(PlaylistIndex + 1);
    }

    /// <summary>Play at the end starts again from the beginning, as in other video players.</summary>
    [RelayCommand]
    private void TogglePause()
    {
        if (IsPaused && Player.IsAtEnd)
        {
            Player.SeekAbsolute(0);
        }

        Player.TogglePause();
    }

    [RelayCommand]
    private void SeekForward()
    {
        Player.SeekRelative(SeekStepSeconds);
    }

    [RelayCommand]
    private void SeekBackward()
    {
        Player.SeekRelative(-SeekStepSeconds);
    }

    [RelayCommand]
    private void LongSeekForward()
    {
        Player.SeekRelative(LongSeekStepSeconds);
    }

    [RelayCommand]
    private void LongSeekBackward()
    {
        Player.SeekRelative(-LongSeekStepSeconds);
    }

    [RelayCommand]
    private void GoToStart()
    {
        Player.SeekAbsolute(0);
    }

    [RelayCommand]
    private void FrameStep()
    {
        Player.FrameStep();
    }

    [RelayCommand]
    private void FrameBackStep()
    {
        Player.FrameBackStep();
    }

    [RelayCommand]
    private void VolumeUp()
    {
        Volume = Math.Min(100, Volume + VolumeStep);
    }

    [RelayCommand]
    private void VolumeDown()
    {
        Volume = Math.Max(0, Volume - VolumeStep);
    }

    [RelayCommand]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
    }

    [RelayCommand]
    private void Faster()
    {
        foreach (SpeedOption option in s_speeds)
        {
            if (option.Value > Speed)
            {
                Speed = option.Value;
                return;
            }
        }
    }

    [RelayCommand]
    private void Slower()
    {
        // Enumerable.Reverse explicitly: on arrays, C# 14 would bind .Reverse() to the in-place span overload.
        foreach (SpeedOption option in Enumerable.Reverse(s_speeds))
        {
            if (option.Value < Speed)
            {
                Speed = option.Value;
                return;
            }
        }
    }

    [RelayCommand]
    private void ResetSpeed()
    {
        Speed = 1;
    }

    [RelayCommand]
    private void ToggleFullScreen()
    {
        IsFullScreen = !IsFullScreen;
    }

    [RelayCommand]
    private void ToggleHelp()
    {
        IsHelpVisible = !IsHelpVisible;
    }

    /// <summary>Pauses and asks for the export dialog for the marked part of the current recording.</summary>
    [RelayCommand(CanExecute = nameof(CanExportClip))]
    private void ExportClip()
    {
        if (!IsPaused)
        {
            Player.TogglePause();
        }

        // Only single tracks can be exported on their own; the "all tracks mixed" entry is not a track.
        List<ClipAudioTrack> tracks =
        [
            .. AudioTracks
                .Where(option => !option.IsMix)
                .Select(option => new ClipAudioTrack(option.TrackIds[0], option.Name)),
        ];
        var range = new ClipRange(Marks.Start, Marks.End);
        ExportClipRequested?.Invoke(Current!, range, tracks);
    }

    private bool CanExportClip()
    {
        return Current is not null && Marks.HasMarks && ClipRange.Validate(Marks.Start, Marks.End) is null;
    }

    private bool HasPrevious()
    {
        return PlaylistIndex > 0;
    }

    private bool HasNext()
    {
        return PlaylistIndex >= 0 && PlaylistIndex < _playlist.Count - 1;
    }

    private void PlayIndex(int index)
    {
        if (index < 0 || index >= _playlist.Count)
        {
            return;
        }

        PlaylistIndex = index;
        Current = _playlist[index];
        ErrorText = null;

        // Only reset the display: a seek here would target the previous (or no) file.
        SetPositionWithoutSeeking(0);
        Duration = Current.Info?.DurationSeconds ?? 0;
        Marks.Reset();
        AudioTracks.Clear();
        SelectedAudioTrack = null;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(PlaylistText));
        OnPropertyChanged(nameof(HasMultipleAudioTracks));

        Player.Load(Current.Model.Path);
    }

    /// <summary>A slider drag changes <see cref="Position"/>; seek unless the change came from the player itself.</summary>
    partial void OnPositionChanged(double value)
    {
        if (!_isPositionFromPlayer)
        {
            Player.SeekAbsolute(value);
        }
    }

    partial void OnVolumeChanged(double value)
    {
        Player.Volume = value;
        _settings.Volume = value;

        // Changing the volume while muted is a clear sign the user wants to hear something.
        if (IsMuted && value > 0)
        {
            IsMuted = false;
        }
    }

    partial void OnIsMutedChanged(bool value)
    {
        Player.Muted = value;
        _settings.Muted = value;
    }

    partial void OnSpeedChanged(double value)
    {
        Player.Speed = value;
    }

    partial void OnDurationChanged(double value)
    {
        Marks.NotifyDurationChanged();
    }

    partial void OnSelectedAudioTrackChanged(AudioTrackOption? value)
    {
        if (value is null || _isApplyingTrackList)
        {
            return;
        }

        if (value.IsMix)
        {
            Player.MixAudioTracks(value.TrackIds);
        }
        else
        {
            Player.SelectAudioTrack(value.TrackIds[0]);
        }
    }

    /// <summary>
    /// The length the library measured when it opened the file wins. While playing, mpv raises its estimate once
    /// its read-ahead reaches video frames that the file's edit list cuts off, which lossless clips end with:
    /// a clip that plays for 3.99 s went to 4.42 s, and the timeline ran past the real end. mpv's value only
    /// fills in for recordings the library hasn't measured yet.
    /// </summary>
    private void OnPlayerDurationChanged(double duration)
    {
        if (Current?.Info is { DurationSeconds: > 0 })
        {
            return;
        }

        Duration = duration;
    }

    private void OnPlayerPositionChanged(double position)
    {
        SetPositionWithoutSeeking(position);
    }

    /// <summary>Updates the timeline without sending a seek to the player.</summary>
    private void SetPositionWithoutSeeking(double position)
    {
        _isPositionFromPlayer = true;
        Position = position;
        _isPositionFromPlayer = false;
    }

    private void OnAudioTracksChanged(IReadOnlyList<AudioTrack> tracks)
    {
        AudioTracks.Clear();

        // NVIDIA records game sound and microphone as separate tracks. Players that only play the first
        // one make the voice seem missing, so all tracks come first and play by default.
        if (tracks.Count > 1)
        {
            AudioTracks.Add(new AudioTrackOption(PlayerStrings.AllTracks, [.. tracks.Select(track => track.Id)]));
        }

        for (int index = 0; index < tracks.Count; index++)
        {
            AudioTracks.Add(new AudioTrackOption(DescribeTrack(tracks[index], index + 1), [tracks[index].Id]));
        }

        OnPropertyChanged(nameof(HasMultipleAudioTracks));

        if (tracks.Count > 1)
        {
            SelectedAudioTrack = AudioTracks[0];
        }
        else
        {
            // mpv already plays the only track; showing it must not apply it again.
            _isApplyingTrackList = true;
            SelectedAudioTrack = AudioTracks.FirstOrDefault();
            _isApplyingTrackList = false;
        }
    }

    private void OnPlaybackEnded(string? error)
    {
        if (error is not null)
        {
            ErrorText = Texts.Format(PlayerStrings.PlaybackError, error);
        }
    }

    private static string DescribeTrack(AudioTrack track, int number)
    {
        string name = !string.IsNullOrWhiteSpace(track.Title) ? track.Title : Texts.Format(PlayerStrings.TrackNumber, number);
        return string.IsNullOrWhiteSpace(track.Language) ? name : $"{name} ({track.Language})";
    }

}
