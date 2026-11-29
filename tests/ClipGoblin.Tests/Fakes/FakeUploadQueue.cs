using ClipGoblin.App.Services;
using ClipGoblin.Core.YouTube;

namespace ClipGoblin.Tests.Fakes;

/// <summary>An upload queue that only changes when the test says so, and records what the UI asked for.</summary>
internal sealed class FakeUploadQueue : IUploadQueue
{
    private readonly List<UploadJob> _jobs = [];

    public event EventHandler<UploadJob>? JobChanged;

    public event EventHandler<Guid>? JobRemoved;

    public IReadOnlyList<UploadJob> Jobs => [.. _jobs];

    public List<Guid> Cancelled { get; } = [];

    public List<Guid> Retried { get; } = [];

    public List<Guid> Removed { get; } = [];

    public bool IsStarted { get; private set; }

    public UploadJob Enqueue(string filePath, VideoMetadata metadata)
    {
        var job = new UploadJob(Guid.NewGuid(), filePath, metadata, UploadState.Queued, 0, null, null, null, null, DateTimeOffset.Now);
        _jobs.Insert(0, job);
        return job;
    }

    public void Cancel(Guid id)
    {
        Cancelled.Add(id);
    }

    public void Retry(Guid id)
    {
        Retried.Add(id);
    }

    public void Remove(Guid id)
    {
        Removed.Add(id);
        if (_jobs.RemoveAll(job => job.Id == id) > 0)
        {
            JobRemoved?.Invoke(this, id);
        }
    }

    public void Start()
    {
        IsStarted = true;
    }

    /// <summary>Changes a job the way the real queue would and raises <see cref="JobChanged"/>.</summary>
    public void Update(UploadJob job)
    {
        int index = _jobs.FindIndex(existing => existing.Id == job.Id);
        _jobs[index] = job;
        JobChanged?.Invoke(this, job);
    }
}

/// <summary>
/// Runs posted actions right away, so tests don't need a UI thread. Like the real UI thread it runs
/// one action at a time, even when background workers post concurrently.
/// </summary>
internal sealed class InlineUiDispatcher : IUiDispatcher
{
    private readonly Lock _lock = new();

    public void Post(Action action)
    {
        lock (_lock)
        {
            action();
        }
    }
}
