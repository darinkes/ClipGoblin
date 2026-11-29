using ClipGoblin.App.Resources;
using ClipGoblin.App.Services;
using ClipGoblin.Core;
using ClipGoblin.Core.Clips;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Media.Export;
using ClipGoblin.Media.Mpv;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>
/// Switches between the library and the player, and runs the flows that span both:
/// exporting a clip and uploading a recording or clip to YouTube.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly IClipExporter _exporter;
    private readonly IDialogService _dialogs;
    private readonly AppSettings _settings;

    public MainWindowViewModel(
        LibraryViewModel library,
        PlayerViewModel player,
        IClipExporter exporter,
        IDialogService dialogs,
        AppSettings settings,
        LanguageSettingsViewModel language)
    {
        Library = library;
        Player = player;
        _exporter = exporter;
        _dialogs = dialogs;
        _settings = settings;

        Settings = new SettingsViewModel(library, language);

        Library.PlayRequested += OpenPlayer;
        Library.UploadRequested += recording => OnUploadRequested(recording.Model);
        Library.SettingsRequested += () => IsSettingsOpen = true;
        Settings.CloseRequested += () => IsSettingsOpen = false;
        Player.CloseRequested += () => IsPlayerOpen = false;
        Player.ExportClipRequested += OnExportClipRequested;
    }

    public LibraryViewModel Library { get; }

    public PlayerViewModel Player { get; }

    public SettingsViewModel Settings { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryShown))]
    public partial bool IsPlayerOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryShown))]
    public partial bool IsSettingsOpen { get; set; }

    /// <summary>The library is the page underneath; the player and the settings each cover it.</summary>
    public bool IsLibraryShown => !IsPlayerOpen && !IsSettingsOpen;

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
            var exportClip = new ExportClipViewModel(_exporter, recording, range, tracks, File.Exists)
            {
                CanUploadToYouTube = Library.YouTube.IsAvailable,
            };
            string? exportedPath = null;

            // The new clip lies in the replay folder, so a rescan shows it in the library.
            exportClip.Exported += path =>
            {
                exportedPath = path;
                Library.RefreshCommand.Execute(null);
            };

            await exportClip.InitializeAsync();
            await _dialogs.ShowExportClipAsync(exportClip);

            if (exportClip.IsUploadRequested && exportedPath is not null)
            {
                // The clip keeps the source's game, date and Highlight label, which make a good default title.
                await RequestUploadAsync(recording.Model with { Path = exportedPath });
            }
        }
        catch (Exception e) when (e is ClipExportException or MpvException or IOException or TimeoutException)
        {
            await _dialogs.ShowErrorAsync(LibraryStrings.ExportNotPossible, e.Message);
        }
    }

    private async void OnUploadRequested(Recording recording)
    {
        // async void is unavoidable for an event handler; RequestUploadAsync handles its own failures.
        await RequestUploadAsync(recording);
    }

    /// <summary>Asks for title, visibility and so on, then queues the upload; it runs in the background.</summary>
    private async Task RequestUploadAsync(Recording recording)
    {
        if (Library.Uploads is null)
        {
            return;
        }

        var upload = new UploadDialogViewModel(recording, _settings.UploadPrivacy, Library.YouTube);
        bool confirmed = await _dialogs.ShowUploadAsync(upload);
        if (!confirmed)
        {
            return;
        }

        VideoMetadata metadata = upload.CreateMetadata();
        _settings.UploadPrivacy = metadata.Privacy;
        try
        {
            Library.Uploads.Enqueue(recording.Path, metadata);
        }
        catch (ArgumentException e)
        {
            await _dialogs.ShowErrorAsync(LibraryStrings.UploadNotPossible, e.Message);
        }
    }
}
