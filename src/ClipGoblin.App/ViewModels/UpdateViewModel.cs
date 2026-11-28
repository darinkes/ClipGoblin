using ClipGoblin.Core;
using ClipGoblin.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>
/// Update checks and installing new versions. Nothing is downloaded until the user agrees, and with
/// "check at startup" turned off GitHub is only contacted when the user asks (the privacy policy says so).
/// </summary>
public sealed partial class UpdateViewModel : ObservableObject
{
    private static readonly Uri s_releasesPage = new($"{VelopackUpdateService.RepositoryUrl}/releases");

    private readonly IUpdateService _updates;
    private readonly AppSettings _settings;
    private readonly Action _saveSettings;
    private readonly Action<Uri> _openBrowser;
    private readonly UploadsViewModel? _uploads;

    /// <param name="uploads">Running uploads stop for the restart; null when YouTube isn't set up.</param>
    public UpdateViewModel(
        IUpdateService updates,
        AppSettings settings,
        Action saveSettings,
        Action<Uri> openBrowser,
        UploadsViewModel? uploads)
    {
        _updates = updates;
        _settings = settings;
        _saveSettings = saveSettings;
        _openBrowser = openBrowser;
        _uploads = uploads;
        if (_uploads is not null)
        {
            _uploads.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(UploadsViewModel.IsUploading))
                {
                    OnPropertyChanged(nameof(RestartHint));
                }
            };
        }
    }

    /// <summary>Warns before restarting that a running upload pauses; null when there is nothing to warn about.</summary>
    public string? RestartHint => _uploads?.IsUploading == true
        ? "An upload is running. It will continue after the restart."
        : null;

    /// <summary>False for the portable zip and development builds; they get a link to the releases page instead.</summary>
    public bool CanUpdate => _updates.CanUpdate;

    public string VersionText => $"ClipGoblin {_updates.CurrentVersion}";

    public bool CheckAtStartup
    {
        get => _settings.CheckForUpdates;
        set
        {
            if (_settings.CheckForUpdates == value)
            {
                return;
            }

            _settings.CheckForUpdates = value;
            _saveSettings();
            OnPropertyChanged();
        }
    }

    /// <summary>The newer version found by the last check, until installed or put off with "Later".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(AvailableText))]
    [NotifyCanExecuteChangedFor(nameof(DownloadAndRestartCommand))]
    public partial AvailableUpdate? Available { get; private set; }

    public bool IsUpdateAvailable => Available is not null;

    public string AvailableText => Available is null ? "" : $"ClipGoblin {Available.Version} is available.";

    /// <summary>Download progress from 0 to 1.</summary>
    [ObservableProperty]
    public partial double DownloadProgress { get; private set; }

    /// <summary>Result of a check the user started, or why a download failed; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    /// <summary>The quiet check at startup: does nothing when turned off and never bothers the user with errors.</summary>
    public async Task CheckAtStartupAsync()
    {
        try
        {
            Available = await _updates.CheckAsync(CancellationToken.None);
        }
        catch (UpdateException)
        {
            // Offline or GitHub unavailable: try again on the next start, the user didn't ask for this check.
        }
    }

    [RelayCommand]
    private async Task CheckNowAsync()
    {
        StatusText = "Checking for updates…";
        try
        {
            Available = await _updates.CheckNowAsync(CancellationToken.None);
            StatusText = Available is null ? "You have the latest version." : null;
        }
        catch (UpdateException e)
        {
            StatusText = $"Couldn't check for updates: {e.Message}";
        }
    }

    [RelayCommand(CanExecute = nameof(IsUpdateAvailable), IncludeCancelCommand = true)]
    private async Task DownloadAndRestartAsync(CancellationToken cancellationToken)
    {
        AvailableUpdate update = Available!;
        StatusText = null;
        DownloadProgress = 0;
        var progress = new Progress<int>(percent => DownloadProgress = percent / 100.0);
        try
        {
            await _updates.DownloadAsync(update, progress, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (UpdateException e)
        {
            StatusText = $"The download failed: {e.Message}";
            return;
        }

        _updates.ApplyAndRestart(update);
    }

    [RelayCommand]
    private void Later()
    {
        DownloadAndRestartCancelCommand.Execute(null);
        Available = null;
    }

    [RelayCommand]
    private void OpenReleasesPage()
    {
        _openBrowser(s_releasesPage);
    }
}
