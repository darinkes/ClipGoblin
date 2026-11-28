using System.Globalization;
using ClipGoblin.Core;
using ClipGoblin.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>Phase-0 spike: one player that auto-loads the newest replay.</summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private bool _isPositionFromPlayer;

    public MainWindowViewModel()
    {
        // Created on the UI thread, so the player's events arrive on the UI thread.
        Player = new MpvPlayer();
        Player.PositionChanged += OnPlayerPositionChanged;
        Player.DurationChanged += duration => Duration = duration;
        Player.PausedChanged += paused => IsPaused = paused;
        Player.PlaybackEnded += OnPlaybackEnded;

        Folder = ReplayFolderLocator.Resolve();
        Status = $"Replay folder: {Folder.Path} (from {Folder.Source})";
    }

    public MpvPlayer Player { get; }

    public ReplayFolder Folder { get; }

    [ObservableProperty]
    public partial string Title { get; set; } = "ClipGoblin";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    public partial double Position { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TimeText))]
    public partial double Duration { get; set; }

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    public string TimeText => $"{FormatTime(Position)} / {FormatTime(Duration)}";

    public void LoadNewestReplay()
    {
        FileInfo? newest = EnumerateVideos(Folder.Path).MaxBy(file => file.LastWriteTimeUtc);
        if (newest is null)
        {
            Status = $"No videos found in {Folder.Path}";
            return;
        }

        Load(newest.FullName);
    }

    public void Load(string path)
    {
        Title = $"ClipGoblin – {Path.GetFileName(path)}";
        Player.Load(path);
    }

    public void Dispose()
    {
        Player.Dispose();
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
            Status = $"Playback error: {error}";
        }
    }

    private static IEnumerable<FileInfo> EnumerateVideos(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return new DirectoryInfo(root).EnumerateFiles("*.mp4", options);
    }

    private static string FormatTime(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss\.f");
    }
}
