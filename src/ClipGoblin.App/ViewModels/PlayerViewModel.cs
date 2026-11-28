using System.Globalization;
using ClipGoblin.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>The player page: plays one recording with basic transport controls.</summary>
public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private bool _isPositionFromPlayer;

    public PlayerViewModel()
    {
        // Created on the UI thread, so the player's events arrive on the UI thread.
        Player = new MpvPlayer();
        Player.PositionChanged += OnPlayerPositionChanged;
        Player.DurationChanged += duration => Duration = duration;
        Player.PausedChanged += paused => IsPaused = paused;
        Player.PlaybackEnded += OnPlaybackEnded;
    }

    /// <summary>Raised when the user wants to go back to the library.</summary>
    public event Action? CloseRequested;

    public MpvPlayer Player { get; }

    [ObservableProperty]
    public partial string Title { get; set; } = "";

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

    public string TimeText => $"{FormatTime(Position)} / {FormatTime(Duration)}";

    public void Open(RecordingViewModel recording)
    {
        Title = recording.Title;
        ErrorText = null;
        Position = 0;
        Duration = recording.Info?.DurationSeconds ?? 0;
        Player.Load(recording.Model.Path);
    }

    public void Dispose()
    {
        Player.Dispose();
    }

    [RelayCommand]
    private void Close()
    {
        Player.Stop();
        CloseRequested?.Invoke();
    }

    [RelayCommand]
    private void TogglePause()
    {
        Player.TogglePause();
    }

    [RelayCommand]
    private void SeekBy(string seconds)
    {
        Player.SeekRelative(double.Parse(seconds, CultureInfo.InvariantCulture));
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

    /// <summary>A slider drag changes <see cref="Position"/>; seek unless the change came from mpv itself.</summary>
    partial void OnPositionChanged(double value)
    {
        if (!_isPositionFromPlayer)
        {
            Player.SeekAbsolute(value);
        }
    }

    private void OnPlayerPositionChanged(double position)
    {
        _isPositionFromPlayer = true;
        Position = position;
        _isPositionFromPlayer = false;
    }

    private void OnPlaybackEnded(string? error)
    {
        if (error is not null)
        {
            ErrorText = $"Playback error: {error}";
        }
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss\.f");
    }
}
