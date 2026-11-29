using ClipGoblin.App.Resources;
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
    private readonly Action _requestShutdown;

    /// <param name="uploads">Running uploads stop for the restart; null when YouTube isn't set up.</param>
    /// <param name="requestShutdown">
    /// Closes the app the normal way, so uploads stop cleanly and settings are saved before the update installs.
    /// </param>
    public UpdateViewModel(
        IUpdateService updates,
        AppSettings settings,
        Action saveSettings,
        Action<Uri> openBrowser,
        UploadsViewModel? uploads,
        Action requestShutdown)
    {
        _updates = updates;
        _settings = settings;
        _saveSettings = saveSettings;
        _openBrowser = openBrowser;
        _uploads = uploads;
        _requestShutdown = requestShutdown;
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
        ? UpdateStrings.RestartHint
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

            // Changing it in the settings means the user knows about the check; the notice has done its job.
            _settings.CheckForUpdates = value;
            _settings.UpdateCheckNoticeSeen = true;
            _saveSettings();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsCheckNoticeShown));
        }
    }

    /// <summary>
    /// First start of an installed copy: tells the user that ClipGoblin asks GitHub for updates, before it does.
    /// Copies that can't update never ask, so they don't need the notice.
    /// </summary>
    public bool IsCheckNoticeShown => CanUpdate && _settings.CheckForUpdates && !_settings.UpdateCheckNoticeSeen;

    /// <summary>The newer version found by the last check, until installed or put off with "Later".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUpdateAvailable), nameof(AvailableText))]
    [NotifyCanExecuteChangedFor(nameof(DownloadAndRestartCommand))]
    public partial AvailableUpdate? Available { get; private set; }

    public bool IsUpdateAvailable => Available is not null;

    public string AvailableText => Available is null ? "" : Texts.Format(UpdateStrings.Available, Available.Version);

    /// <summary>Download progress from 0 to 1.</summary>
    [ObservableProperty]
    public partial double DownloadProgress { get; private set; }

    /// <summary>Result of a check the user started, or why a download failed; null when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string? StatusText { get; private set; }

    /// <summary>
    /// The quiet check at startup: does nothing when turned off, waits for the answer to the first-start notice,
    /// and never bothers the user with errors.
    /// </summary>
    public async Task CheckAtStartupAsync()
    {
        if (IsCheckNoticeShown)
        {
            return;
        }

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
        StatusText = UpdateStrings.Checking;
        try
        {
            Available = await _updates.CheckNowAsync(CancellationToken.None);
            StatusText = Available is null ? UpdateStrings.UpToDate : null;
        }
        catch (UpdateException e)
        {
            StatusText = Texts.Format(UpdateStrings.CheckFailed, e.Message);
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
            StatusText = Texts.Format(UpdateStrings.DownloadFailed, e.Message);
            return;
        }

        try
        {
            // The updater waits for this process to exit, then installs and starts the new version.
            _updates.PrepareRestart(update);
        }
        catch (UpdateException e)
        {
            StatusText = Texts.Format(UpdateStrings.InstallFailed, e.Message);
            return;
        }

        _requestShutdown();
    }

    /// <summary>"OK" on the first-start notice: from now on the startup check runs, starting right away.</summary>
    [RelayCommand]
    private Task KeepCheckingAsync()
    {
        _settings.UpdateCheckNoticeSeen = true;
        _saveSettings();
        OnPropertyChanged(nameof(IsCheckNoticeShown));
        return CheckAtStartupAsync();
    }

    /// <summary>"Turn off" on the first-start notice: GitHub is only asked when the user checks by hand.</summary>
    [RelayCommand]
    private void TurnOffChecks()
    {
        CheckAtStartup = false;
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
