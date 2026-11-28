using ClipGoblin.App.Services;
using ClipGoblin.Core.Clips;
using ClipGoblin.Media.Export;
using ClipGoblin.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>Switches between the library and the player, and opens the export dialog for clips.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly IClipExporter _exporter;
    private readonly IDialogService _dialogs;

    public MainWindowViewModel(LibraryViewModel library, PlayerViewModel player, IClipExporter exporter, IDialogService dialogs)
    {
        Library = library;
        Player = player;
        _exporter = exporter;
        _dialogs = dialogs;

        Library.PlayRequested += OpenPlayer;
        Player.CloseRequested += () => IsPlayerOpen = false;
        Player.ExportClipRequested += OnExportClipRequested;
    }

    public LibraryViewModel Library { get; }

    public PlayerViewModel Player { get; }

    [ObservableProperty]
    public partial bool IsPlayerOpen { get; set; }

    /// <summary>Opens the player on the recordings currently shown, so Previous/Next follow the library's order.</summary>
    private void OpenPlayer(RecordingViewModel recording)
    {
        List<RecordingViewModel> playlist = [.. Library.Recordings];
        Player.Open(playlist, playlist.IndexOf(recording));
        IsPlayerOpen = true;
    }

    private async void OnExportClipRequested(RecordingViewModel recording, ClipRange range, IReadOnlyList<ClipAudioTrack> tracks)
    {
        // async void is unavoidable for an event handler; every failure is handled here.
        try
        {
            var exportClip = new ExportClipViewModel(_exporter, recording, range, tracks, File.Exists);

            // The new clip lies in the replay folder, so a rescan shows it in the library.
            exportClip.Exported += _ => Library.RefreshCommand.Execute(null);

            await exportClip.InitializeAsync();
            await _dialogs.ShowExportClipAsync(exportClip);
        }
        catch (Exception e) when (e is ClipExportException or MpvException or IOException or TimeoutException)
        {
            await _dialogs.ShowErrorAsync("Export not possible", e.Message);
        }
    }
}
