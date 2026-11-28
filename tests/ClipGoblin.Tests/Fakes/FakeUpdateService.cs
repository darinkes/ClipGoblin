using ClipGoblin.Core.Updates;

namespace ClipGoblin.Tests.Fakes;

/// <summary>An update service that never talks to GitHub; tests decide what a check finds.</summary>
internal sealed class FakeUpdateService(Func<bool> isCheckEnabled) : IUpdateService
{
    public bool CanUpdate { get; set; } = true;

    public string CurrentVersion { get; set; } = "0.1.0";

    /// <summary>What the next check returns.</summary>
    public AvailableUpdate? NextUpdate { get; set; }

    /// <summary>Thrown by the next check or download instead of returning.</summary>
    public UpdateException? NextError { get; set; }

    /// <summary>How often GitHub would have been contacted.</summary>
    public int Requests { get; private set; }

    public List<int> ReportedProgress { get; } = [];

    /// <summary>The update the updater was started for.</summary>
    public AvailableUpdate? Prepared { get; private set; }

    /// <summary>Thrown by PrepareRestart, e.g. when the updater can't be started.</summary>
    public UpdateException? PrepareError { get; set; }

    public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        return isCheckEnabled() ? CheckNowAsync(cancellationToken) : Task.FromResult<AvailableUpdate?>(null);
    }

    public Task<AvailableUpdate?> CheckNowAsync(CancellationToken cancellationToken)
    {
        if (!CanUpdate)
        {
            return Task.FromResult<AvailableUpdate?>(null);
        }

        Requests++;
        ThrowIfError();
        return Task.FromResult(NextUpdate);
    }

    public Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        Requests++;
        ThrowIfError();
        foreach (int percent in (int[])[0, 50, 100])
        {
            ReportedProgress.Add(percent);
            progress?.Report(percent);
        }

        return Task.CompletedTask;
    }

    public void PrepareRestart(AvailableUpdate update)
    {
        if (PrepareError is { } error)
        {
            throw error;
        }

        Prepared = update;
    }

    private void ThrowIfError()
    {
        if (NextError is { } error)
        {
            NextError = null;
            throw error;
        }
    }
}
