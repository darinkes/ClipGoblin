using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipGoblin.Core.YouTube;

public enum UploadState
{
    Queued,
    Uploading,
    Completed,
    Failed,
    Cancelled,
}

/// <summary>One video in the upload queue, as the UI sees it.</summary>
/// <param name="Progress">0 to 1.</param>
/// <param name="Remaining">Estimated time left while uploading, otherwise null.</param>
/// <param name="ErrorCode">Machine-readable reason of a failure, e.g. "notSignedIn" or "quotaExceeded".</param>
public sealed record UploadJob(
    Guid Id,
    string FilePath,
    VideoMetadata Metadata,
    UploadState State,
    double Progress,
    TimeSpan? Remaining,
    string? VideoId,
    string? Error,
    string? ErrorCode,
    DateTimeOffset CreatedAt)
{
    public Uri? WatchUri => VideoId is null ? null : new UploadedVideo(VideoId).WatchUri;

    public bool IsFinished => State is UploadState.Completed or UploadState.Failed or UploadState.Cancelled;
}

/// <summary>Uploads videos one after another and remembers them across app restarts.</summary>
public interface IUploadQueue
{
    /// <summary>A snapshot of all jobs, newest first.</summary>
    IReadOnlyList<UploadJob> Jobs { get; }

    /// <summary>Raised on a background thread whenever a job changes; progress at most about four times a second.</summary>
    event EventHandler<UploadJob>? JobChanged;

    /// <summary>Raised with the job's ID after <see cref="Remove"/> took a job off the list, on the caller's thread.</summary>
    event EventHandler<Guid>? JobRemoved;

    UploadJob Enqueue(string filePath, VideoMetadata metadata);

    /// <summary>Stops a queued or running upload.</summary>
    void Cancel(Guid id);

    /// <summary>Queues a failed or cancelled upload again; it continues where it stopped if YouTube still has the part.</summary>
    void Retry(Guid id);

    /// <summary>Removes a finished job from the list.</summary>
    void Remove(Guid id);

    /// <summary>Starts working through the queue, including uploads interrupted by closing the app.</summary>
    void Start();
}

/// <summary>
/// The upload queue: one upload at a time, state saved to a JSON file after every change so a restart
/// continues mid-file through the stored resumable session.
/// </summary>
public sealed class YouTubeUploadQueue : IUploadQueue, IAsyncDisposable
{
    /// <summary>YouTube keeps upload sessions for about a week; older ones are started again from scratch.</summary>
    private static readonly TimeSpan s_sessionLifetime = TimeSpan.FromDays(6);

    private static readonly TimeSpan s_progressInterval = TimeSpan.FromMilliseconds(250);

    private readonly IVideoUploader _uploader;
    private readonly string _statePath;
    private readonly TimeProvider _timeProvider;
    private readonly Lock _lock = new();
    private readonly List<StoredJob> _jobs;
    private readonly SemaphoreSlim _workAvailable = new(0);
    private readonly CancellationTokenSource _shutdown = new();

    private Task? _worker;
    private CancellationTokenSource? _currentUpload;
    private Guid? _currentJobId;

    public YouTubeUploadQueue(IVideoUploader uploader, string statePath, TimeProvider timeProvider)
    {
        _uploader = uploader;
        _statePath = statePath;
        _timeProvider = timeProvider;
        _jobs = LoadJobs(statePath);
    }

    public event EventHandler<UploadJob>? JobChanged;

    public event EventHandler<Guid>? JobRemoved;

    public IReadOnlyList<UploadJob> Jobs
    {
        get
        {
            lock (_lock)
            {
                return [.. _jobs.OrderByDescending(job => job.CreatedAt).Select(job => job.ToJob())];
            }
        }
    }

    public UploadJob Enqueue(string filePath, VideoMetadata metadata)
    {
        string? error = metadata.Validate();
        if (error is not null)
        {
            throw new ArgumentException(error, nameof(metadata));
        }

        var job = new StoredJob
        {
            Id = Guid.NewGuid(),
            FilePath = filePath,
            Metadata = metadata,
            State = UploadState.Queued,
            CreatedAt = _timeProvider.GetUtcNow(),
        };
        lock (_lock)
        {
            _jobs.Add(job);
            SaveJobs();
        }

        Publish(job);
        _workAvailable.Release();
        return job.ToJob();
    }

    public void Cancel(Guid id)
    {
        StoredJob? job;
        lock (_lock)
        {
            job = Find(id);
            if (job is null || job.IsFinished)
            {
                return;
            }

            if (_currentJobId == id)
            {
                // The worker marks the job as cancelled once the upload has stopped.
                _currentUpload?.Cancel();
                return;
            }

            job.State = UploadState.Cancelled;
            SaveJobs();
        }

        Publish(job);
    }

    public void Retry(Guid id)
    {
        StoredJob? job;
        lock (_lock)
        {
            job = Find(id);
            if (job is null || job.State is not (UploadState.Failed or UploadState.Cancelled))
            {
                return;
            }

            job.State = UploadState.Queued;
            job.Error = null;
            job.ErrorCode = null;
            SaveJobs();
        }

        Publish(job);
        _workAvailable.Release();
    }

    public void Remove(Guid id)
    {
        lock (_lock)
        {
            StoredJob? job = Find(id);
            if (job is null || !job.IsFinished)
            {
                return;
            }

            _jobs.Remove(job);
            SaveJobs();
        }

        JobRemoved?.Invoke(this, id);
    }

    public void Start()
    {
        lock (_lock)
        {
            _worker ??= Task.Run(() => RunAsync(_shutdown.Token));
        }
    }

    /// <summary>Stops the running upload; it stays queued and continues on the next start.</summary>
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_worker is not null)
        {
            await _worker.ConfigureAwait(false);
        }

        _shutdown.Dispose();
        _workAvailable.Dispose();
    }

    private async Task RunAsync(CancellationToken shutdownToken)
    {
        while (!shutdownToken.IsCancellationRequested)
        {
            StoredJob? job = TakeNextJob();
            if (job is null)
            {
                try
                {
                    await _workAvailable.WaitAsync(shutdownToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            await UploadAsync(job, shutdownToken).ConfigureAwait(false);
        }
    }

    /// <summary>Picks the oldest queued job and marks it as uploading.</summary>
    private StoredJob? TakeNextJob()
    {
        StoredJob? job;
        lock (_lock)
        {
            job = _jobs.Where(candidate => candidate.State == UploadState.Queued).MinBy(candidate => candidate.CreatedAt);
            if (job is null)
            {
                return null;
            }

            job.State = UploadState.Uploading;
            job.Remaining = null;
            _currentJobId = job.Id;
            _currentUpload = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
            SaveJobs();
        }

        Publish(job);
        return job;
    }

    private async Task UploadAsync(StoredJob job, CancellationToken shutdownToken)
    {
        CancellationToken cancellationToken = _currentUpload!.Token;
        try
        {
            Uri session = await GetSessionAsync(job, cancellationToken).ConfigureAwait(false);
            var progress = new ThrottledProgress(this, job, _timeProvider);
            UploadedVideo video = await _uploader.UploadAsync(session, job.FilePath, progress, cancellationToken).ConfigureAwait(false);
            Finish(job, UploadState.Completed, video.VideoId, error: null, errorCode: null);
        }
        catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
        {
            // The app is closing: keep the job queued so the next start continues it.
            Finish(job, UploadState.Queued, videoId: null, error: null, errorCode: null);
        }
        catch (OperationCanceledException)
        {
            Finish(job, UploadState.Cancelled, videoId: null, error: null, errorCode: null);
        }
        catch (YouTubeException exception)
        {
            if (exception.Reason is "404" or "410")
            {
                // The stored session has expired; a retry starts a new one.
                job.SessionUri = null;
            }

            Finish(job, UploadState.Failed, videoId: null, exception.Message, exception.Reason);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Finish(job, UploadState.Failed, videoId: null, $"The clip cannot be read: {exception.Message}", "fileUnreadable");
        }
        catch (HttpRequestException exception)
        {
            Finish(job, UploadState.Failed, videoId: null, $"No connection to YouTube: {exception.Message}", "network");
        }
    }

    /// <summary>Reuses the stored upload session while YouTube still has it, otherwise starts a new one.</summary>
    private async Task<Uri> GetSessionAsync(StoredJob job, CancellationToken cancellationToken)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (job.SessionUri is not null && now - job.SessionCreatedAt < s_sessionLifetime)
        {
            return job.SessionUri;
        }

        long fileLength = new FileInfo(job.FilePath).Length;
        Uri session = await _uploader.StartSessionAsync(job.Metadata, fileLength, cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            job.SessionUri = session;
            job.SessionCreatedAt = now;
            SaveJobs();
        }

        return session;
    }

    private void Finish(StoredJob job, UploadState state, string? videoId, string? error, string? errorCode)
    {
        lock (_lock)
        {
            job.State = state;
            job.VideoId = videoId ?? job.VideoId;
            job.Error = error;
            job.ErrorCode = errorCode;
            job.Remaining = null;
            if (state == UploadState.Completed)
            {
                job.Progress = 1;
                job.SessionUri = null;
            }

            _currentJobId = null;
            _currentUpload?.Dispose();
            _currentUpload = null;
            SaveJobs();
        }

        Publish(job);
    }

    private StoredJob? Find(Guid id)
    {
        return _jobs.Find(job => job.Id == id);
    }

    private void Publish(StoredJob job)
    {
        UploadJob snapshot;
        lock (_lock)
        {
            snapshot = job.ToJob();
        }

        JobChanged?.Invoke(this, snapshot);
    }

    /// <summary>Writes the queue; callers hold the lock. A temporary file keeps a crash from corrupting it.</summary>
    private void SaveJobs()
    {
        string temporaryPath = _statePath + ".tmp";
        using (FileStream stream = File.Create(temporaryPath))
        {
            JsonSerializer.Serialize(stream, _jobs, UploadQueueJsonContext.Default.ListStoredJob);
        }

        File.Move(temporaryPath, _statePath, overwrite: true);
    }

    private static List<StoredJob> LoadJobs(string statePath)
    {
        if (!File.Exists(statePath))
        {
            return [];
        }

        try
        {
            using FileStream stream = File.OpenRead(statePath);
            List<StoredJob> jobs = JsonSerializer.Deserialize(stream, UploadQueueJsonContext.Default.ListStoredJob) ?? [];

            // Uploads that were running when the app closed continue on the next start.
            foreach (StoredJob job in jobs.Where(job => job.State == UploadState.Uploading))
            {
                job.State = UploadState.Queued;
            }

            return jobs;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            return [];
        }
    }

    /// <summary>Reports progress with a time estimate, at most every <see cref="s_progressInterval"/>.</summary>
    private sealed class ThrottledProgress(YouTubeUploadQueue queue, StoredJob job, TimeProvider timeProvider) : IProgress<UploadProgress>
    {
        private readonly long _startedAt = timeProvider.GetTimestamp();
        private readonly double _startFraction = job.Progress;
        private long _lastReport;

        public void Report(UploadProgress value)
        {
            long now = timeProvider.GetTimestamp();
            if (_lastReport != 0 && timeProvider.GetElapsedTime(_lastReport, now) < s_progressInterval)
            {
                return;
            }

            _lastReport = now;
            TimeSpan elapsed = timeProvider.GetElapsedTime(_startedAt, now);
            double done = value.Fraction - _startFraction;
            lock (queue._lock)
            {
                job.Progress = value.Fraction;
                job.Remaining = done > 0.01 ? elapsed * ((1 - value.Fraction) / done) : null;
            }

            queue.Publish(job);
        }
    }
}

/// <summary>A queue entry as stored on disk, including the resumable session the UI does not need.</summary>
internal sealed class StoredJob
{
    public Guid Id { get; set; }

    public string FilePath { get; set; } = "";

    public VideoMetadata Metadata { get; set; } = new("", "", [], VideoPrivacy.Private);

    public UploadState State { get; set; }

    public double Progress { get; set; }

    [JsonIgnore]
    public TimeSpan? Remaining { get; set; }

    public string? VideoId { get; set; }

    public string? Error { get; set; }

    public string? ErrorCode { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Uri? SessionUri { get; set; }

    public DateTimeOffset SessionCreatedAt { get; set; }

    [JsonIgnore]
    public bool IsFinished => State is UploadState.Completed or UploadState.Failed or UploadState.Cancelled;

    public UploadJob ToJob()
    {
        return new UploadJob(Id, FilePath, Metadata, State, Progress, Remaining, VideoId, Error, ErrorCode, CreatedAt);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(List<StoredJob>))]
internal sealed partial class UploadQueueJsonContext : JsonSerializerContext;
