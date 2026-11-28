using Velopack;
using Velopack.Sources;

namespace ClipGoblin.Core.Updates;

/// <summary>A newer version that can be downloaded and installed.</summary>
public sealed record AvailableUpdate(string Version, string? ReleaseNotesMarkdown)
{
    /// <summary>Velopack's own description, needed to download and apply this update.</summary>
    internal UpdateInfo? Info { get; init; }
}

/// <summary>Checks GitHub Releases for new versions and installs them.</summary>
public interface IUpdateService
{
    /// <summary>
    /// False when ClipGoblin was not installed with Setup.exe (portable zip, development build).
    /// Such copies cannot update themselves; the UI can offer a link to the releases page instead.
    /// </summary>
    bool CanUpdate { get; }

    /// <summary>The running version, e.g. "0.1.0".</summary>
    string CurrentVersion { get; }

    /// <summary>
    /// Asks GitHub for a newer version; null when this one is the latest, the copy cannot update itself,
    /// or the user turned update checks off.
    /// </summary>
    /// <exception cref="UpdateException">GitHub cannot be reached or answers with something unusable.</exception>
    Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The user asked to look for updates: checks even when automatic checks are turned off.
    /// Still null for copies that cannot update themselves.
    /// </summary>
    /// <exception cref="UpdateException">GitHub cannot be reached or answers with something unusable.</exception>
    Task<AvailableUpdate?> CheckNowAsync(CancellationToken cancellationToken);

    /// <summary>Downloads the update in the background; <paramref name="progress"/> gets 0 to 100.</summary>
    /// <exception cref="UpdateException">The download failed.</exception>
    Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken);

    /// <summary>
    /// Starts Velopack's updater for a downloaded update. It waits for ClipGoblin to exit, installs the
    /// update and starts the new version. <b>The caller must then shut the app down normally within
    /// 60 seconds</b>; after that the updater gives up and the update is applied on the next start.
    /// </summary>
    /// <exception cref="UpdateException">The updater cannot be started.</exception>
    void PrepareRestart(AvailableUpdate update);
}

public sealed class UpdateException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>Updates through Velopack from the project's GitHub Releases.</summary>
public sealed class VelopackUpdateService : IUpdateService
{
    public const string RepositoryUrl = "https://github.com/darinkes/ClipGoblin";

    /// <summary>Null when the process has no Velopack environment (tests, tools); then nothing can update.</summary>
    private readonly UpdateManager? _manager;
    private readonly Func<bool> _isCheckEnabled;

    /// <param name="isCheckEnabled">
    /// Read before every check, e.g. <c>() => settings.CheckForUpdates</c>; while false, nothing is sent to GitHub.
    /// </param>
    public VelopackUpdateService(Func<bool> isCheckEnabled)
        : this(new GithubSource(RepositoryUrl, accessToken: null, prerelease: false), isCheckEnabled)
    {
    }

    internal VelopackUpdateService(IUpdateSource source, Func<bool> isCheckEnabled)
    {
        _isCheckEnabled = isCheckEnabled;
        try
        {
            _manager = new UpdateManager(source);
        }
        catch (InvalidOperationException)
        {
            // VelopackApp.Build().Run() did not run in this process, which Program.Main always does.
            _manager = null;
        }
    }

    public bool CanUpdate => _manager?.IsInstalled == true;

    public string CurrentVersion =>
        _manager?.CurrentVersion?.ToString()
        ?? typeof(VelopackUpdateService).Assembly.GetName().Version?.ToString(3)
        ?? "0.0.0";

    public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        // The user turned automatic checks off: no request to GitHub at all.
        return _isCheckEnabled() ? CheckNowAsync(cancellationToken) : Task.FromResult<AvailableUpdate?>(null);
    }

    public async Task<AvailableUpdate?> CheckNowAsync(CancellationToken cancellationToken)
    {
        if (_manager is null || !_manager.IsInstalled)
        {
            return null;
        }

        UpdateInfo? info;
        try
        {
            info = await _manager.CheckForUpdatesAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException or TimeoutException)
        {
            throw new UpdateException($"Checking for updates failed: {exception.Message}", exception);
        }

        if (info is null)
        {
            return null;
        }

        return new AvailableUpdate(info.TargetFullRelease.Version.ToString(), info.TargetFullRelease.NotesMarkdown)
        {
            Info = info,
        };
    }

    public async Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        UpdateInfo info = update.Info ?? throw new ArgumentException("The update did not come from this service.", nameof(update));
        UpdateManager manager = _manager ?? throw new InvalidOperationException("This copy of ClipGoblin cannot update itself.");
        try
        {
            await manager.DownloadUpdatesAsync(info, percent => progress?.Report(percent), cancelToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidOperationException)
        {
            throw new UpdateException($"Downloading the update failed: {exception.Message}", exception);
        }
    }

    public void PrepareRestart(AvailableUpdate update)
    {
        UpdateInfo info = update.Info ?? throw new ArgumentException("The update did not come from this service.", nameof(update));
        UpdateManager manager = _manager ?? throw new InvalidOperationException("This copy of ClipGoblin cannot update itself.");

        // Unlike ApplyUpdatesAndRestart, this does not kill the process: the app's normal shutdown
        // (stopping uploads, saving settings) still runs before the update is installed.
        try
        {
            manager.WaitExitThenApplyUpdates(info.TargetFullRelease, silent: false, restart: true);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            throw new UpdateException($"The update cannot be installed: {exception.Message}", exception);
        }
    }
}
