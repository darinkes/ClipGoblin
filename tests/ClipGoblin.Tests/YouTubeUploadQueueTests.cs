using System.Collections.Concurrent;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public sealed class YouTubeUploadQueueTests : IDisposable
{
    private static readonly VideoMetadata s_metadata = new("Ace", "", [], VideoPrivacy.Unlisted);
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"clipgoblin-queue-{Guid.NewGuid():N}");
    private readonly string _statePath;
    private readonly string _clip;

    public YouTubeUploadQueueTests()
    {
        Directory.CreateDirectory(_directory);
        _statePath = Path.Combine(_directory, "uploads.json");
        _clip = Path.Combine(_directory, "clip.mp4");
        File.WriteAllBytes(_clip, new byte[1000]);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Queued_clip_is_uploaded()
    {
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        var changes = new ConcurrentQueue<UploadJob>();
        queue.JobChanged += (_, job) => changes.Enqueue(job);

        UploadJob job = queue.Enqueue(_clip, s_metadata);
        queue.Start();
        uploader.Finish(job.Id);
        UploadJob done = await WaitForAsync(queue, job.Id, UploadState.Completed);

        Assert.Equal("video-1", done.VideoId);
        Assert.Equal(new Uri("https://youtu.be/video-1"), done.WatchUri);
        Assert.Equal(1, done.Progress);
        Assert.Contains(changes, change => change.State == UploadState.Uploading);
    }

    [Fact]
    public async Task Uploads_run_one_after_another_in_order()
    {
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        UploadJob first = queue.Enqueue(_clip, s_metadata);
        UploadJob second = queue.Enqueue(_clip, s_metadata);

        queue.Start();
        await WaitForAsync(queue, first.Id, UploadState.Uploading);

        Assert.Equal(UploadState.Queued, Get(queue, second.Id).State);
        uploader.Finish(first.Id);
        await WaitForAsync(queue, second.Id, UploadState.Uploading);
        uploader.Finish(second.Id);
        await WaitForAsync(queue, second.Id, UploadState.Completed);
        Assert.Equal([second.Id, first.Id], queue.Jobs.Select(job => job.Id));
    }

    [Fact]
    public async Task Running_upload_can_be_cancelled_and_retried()
    {
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        UploadJob job = queue.Enqueue(_clip, s_metadata);
        queue.Start();
        await WaitForAsync(queue, job.Id, UploadState.Uploading);

        queue.Cancel(job.Id);
        await WaitForAsync(queue, job.Id, UploadState.Cancelled);
        queue.Retry(job.Id);
        await WaitForAsync(queue, job.Id, UploadState.Uploading);
        uploader.Finish(job.Id);
        await WaitForAsync(queue, job.Id, UploadState.Completed);

        // The retry continued in the same upload session.
        Assert.Equal(1, uploader.SessionsStarted);
    }

    [Fact]
    public async Task Failure_keeps_googles_reason_for_the_ui()
    {
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        UploadJob job = queue.Enqueue(_clip, s_metadata);
        queue.Start();
        await WaitForAsync(queue, job.Id, UploadState.Uploading);

        uploader.Fail(job.Id, new YouTubeException("Sign in to YouTube first.", "notSignedIn"));
        UploadJob failed = await WaitForAsync(queue, job.Id, UploadState.Failed);

        Assert.Equal("notSignedIn", failed.ErrorCode);
        Assert.Equal("Sign in to YouTube first.", failed.Error);
    }

    [Fact]
    public async Task Missing_file_fails_instead_of_stopping_the_queue()
    {
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        UploadJob missing = queue.Enqueue(Path.Combine(_directory, "gone.mp4"), s_metadata);
        UploadJob next = queue.Enqueue(_clip, s_metadata);
        queue.Start();

        UploadJob failed = await WaitForAsync(queue, missing.Id, UploadState.Failed);
        await WaitForAsync(queue, next.Id, UploadState.Uploading);

        Assert.Equal("fileUnreadable", failed.ErrorCode);
    }

    [Fact]
    public async Task Interrupted_upload_continues_after_a_restart()
    {
        var uploader = new FakeUploader();
        Guid jobId;
        await using (var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System))
        {
            jobId = queue.Enqueue(_clip, s_metadata).Id;
            queue.Start();
            await WaitForAsync(queue, jobId, UploadState.Uploading);
        }

        await using var restarted = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        Assert.Equal(UploadState.Queued, Get(restarted, jobId).State);
        restarted.Start();
        await WaitForAsync(restarted, jobId, UploadState.Uploading);
        uploader.Finish(jobId);
        await WaitForAsync(restarted, jobId, UploadState.Completed);

        Assert.Equal(1, uploader.SessionsStarted);
    }

    [Fact]
    public async Task Expired_session_is_replaced()
    {
        var clock = new ManualTimeProvider();
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, clock);
        UploadJob job = queue.Enqueue(_clip, s_metadata);
        queue.Start();
        await WaitForAsync(queue, job.Id, UploadState.Uploading);
        queue.Cancel(job.Id);
        await WaitForAsync(queue, job.Id, UploadState.Cancelled);

        clock.Now += TimeSpan.FromDays(7);
        queue.Retry(job.Id);
        await WaitForAsync(queue, job.Id, UploadState.Uploading);

        Assert.Equal(2, uploader.SessionsStarted);
    }

    [Fact]
    public async Task Only_finished_jobs_can_be_removed()
    {
        var uploader = new FakeUploader();
        await using var queue = new YouTubeUploadQueue(uploader, _statePath, TimeProvider.System);
        UploadJob queued = queue.Enqueue(_clip, s_metadata);
        List<Guid> removed = [];
        queue.JobRemoved += (_, id) => removed.Add(id);

        queue.Remove(queued.Id);
        Assert.Single(queue.Jobs);
        Assert.Empty(removed);

        queue.Cancel(queued.Id);
        queue.Remove(queued.Id);
        Assert.Empty(queue.Jobs);
        Assert.Equal([queued.Id], removed);
    }

    [Fact]
    public async Task Invalid_metadata_is_rejected()
    {
        await using var queue = new YouTubeUploadQueue(new FakeUploader(), _statePath, TimeProvider.System);

        Assert.Throws<ArgumentException>(() => queue.Enqueue(_clip, s_metadata with { Title = "" }));
    }

    private static UploadJob Get(IUploadQueue queue, Guid id)
    {
        return queue.Jobs.Single(job => job.Id == id);
    }

    private static async Task<UploadJob> WaitForAsync(IUploadQueue queue, Guid id, UploadState state)
    {
        DateTime deadline = DateTime.UtcNow + s_timeout;
        while (DateTime.UtcNow < deadline)
        {
            UploadJob job = Get(queue, id);
            if (job.State == state)
            {
                return job;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"Job did not reach {state}; it is {Get(queue, id).State}.");
    }

    /// <summary>An uploader whose running upload lasts until the test finishes or fails it.</summary>
    private sealed class FakeUploader : IVideoUploader
    {
        private readonly ConcurrentQueue<TaskCompletionSource<UploadedVideo>> _running = new();
        private int _sessionsStarted;

        public int SessionsStarted => _sessionsStarted;

        public Task<Uri> StartSessionAsync(VideoMetadata metadata, long fileLength, CancellationToken cancellationToken)
        {
            int number = Interlocked.Increment(ref _sessionsStarted);
            return Task.FromResult(new Uri($"https://upload.example/session-{number}"));
        }

        public async Task<UploadedVideo> UploadAsync(Uri sessionUri, string filePath, IProgress<UploadProgress>? progress, CancellationToken cancellationToken)
        {
            // Opening the file mirrors the real uploader, so a missing file fails the same way.
            await using FileStream file = File.OpenRead(filePath);
            progress?.Report(new UploadProgress(500, 1000));
            var upload = new TaskCompletionSource<UploadedVideo>(TaskCreationOptions.RunContinuationsAsynchronously);
            _running.Enqueue(upload);
            using CancellationTokenRegistration registration = cancellationToken.Register(() => upload.TrySetCanceled(cancellationToken));
            return await upload.Task;
        }

        /// <summary>Completes the running upload of <paramref name="jobId"/>; only one runs at a time.</summary>
        public void Finish(Guid jobId)
        {
            TakeRunningUpload().TrySetResult(new UploadedVideo("video-1"));
        }

        public void Fail(Guid jobId, Exception exception)
        {
            TakeRunningUpload().TrySetException(exception);
        }

        /// <summary>Waits until the queue has called <see cref="UploadAsync"/>; it marks the job as uploading just before.</summary>
        private TaskCompletionSource<UploadedVideo> TakeRunningUpload()
        {
            DateTime deadline = DateTime.UtcNow + s_timeout;
            while (DateTime.UtcNow < deadline)
            {
                while (_running.TryDequeue(out TaskCompletionSource<UploadedVideo>? upload))
                {
                    // Skip uploads a cancellation already ended.
                    if (!upload.Task.IsCompleted)
                    {
                        return upload;
                    }
                }

                Thread.Sleep(10);
            }

            throw new TimeoutException("No upload is running.");
        }
    }
}
