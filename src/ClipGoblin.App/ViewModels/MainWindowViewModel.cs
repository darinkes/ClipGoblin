using ClipGoblin.Core;
using ClipGoblin.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>Phase-0 spike: one player, newest replay auto-loaded.</summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private bool _positionFromPlayer;

    public MainWindowViewModel()
    {
        Player = new MpvPlayer();   // created on the UI thread → events arrive on the UI thread
        Player.PositionChanged += p => { _positionFromPlayer = true; Position = p; _positionFromPlayer = false; };
        Player.DurationChanged += d => Duration = d;
        Player.PausedChanged += p => IsPaused = p;
        Player.PlaybackEnded += err => { if (err is not null) Status = $"Playback error: {err}"; };

        Folder = ReplayFolderLocator.Resolve();
        Status = $"Replay folder: {Folder.Path} (from {Folder.Source})";
    }

    public MpvPlayer Player { get; }
    public ReplayFolder Folder { get; }

    [ObservableProperty] public partial string Title { get; set; } = "ClipGoblin";
    [ObservableProperty] public partial string Status { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimeText))]
    public partial double Position { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TimeText))]
    public partial double Duration { get; set; }

    [ObservableProperty] public partial bool IsPaused { get; set; }

    public string TimeText => $"{Format(Position)} / {Format(Duration)}";

    // Slider drag → seek (but not when the change came from mpv itself).
    partial void OnPositionChanged(double value)
    {
        if (!_positionFromPlayer) Player.SeekAbsolute(value);
    }

    public void LoadNewestReplay()
    {
        var newest = EnumerateVideos(Folder.Path).MaxBy(f => f.LastWriteTimeUtc);
        if (newest is null) { Status = $"No videos found in {Folder.Path}"; return; }
        Load(newest.FullName);
    }

    public void Load(string path)
    {
        Title = $"ClipGoblin – {Path.GetFileName(path)}";
        Player.Load(path);
    }

    [RelayCommand] private void TogglePause() => Player.TogglePause();
    [RelayCommand] private void SeekBy(string seconds) => Player.Command("seek", seconds, "relative+exact");
    [RelayCommand] private void FrameStep() => Player.FrameStep();
    [RelayCommand] private void FrameBackStep() => Player.FrameBackStep();

    private static IEnumerable<FileInfo> EnumerateVideos(string root)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        return new DirectoryInfo(root).EnumerateFiles("*.mp4", options);
    }

    private static string Format(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds)).ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss\.f");

    public void Dispose() => Player.Dispose();
}
