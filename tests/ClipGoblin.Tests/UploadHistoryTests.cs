using ClipGoblin.Core.Library;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;
using Microsoft.Data.Sqlite;

namespace ClipGoblin.Tests;

public sealed class UploadHistoryTests : IDisposable
{
    private static readonly VideoMetadata s_metadata = new("Clutch ace", "", [], VideoPrivacy.Unlisted);

    private readonly string _directory = Directory.CreateTempSubdirectory("clipgoblin-history").FullName;
    private readonly List<LibraryDatabase> _databases = [];
    private readonly FakeUploadQueue _queue = new();
    private readonly ManualTimeProvider _clock = new();

    public void Dispose()
    {
        foreach (LibraryDatabase database in _databases)
        {
            database.Dispose();
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void Finished_upload_is_remembered_and_reported()
    {
        // Arrange
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        int changes = 0;
        history.Changed += (_, _) => changes++;

        // Act
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123" });

        // Assert
        UploadRecord? found = history.Find(clip, 100);
        Assert.Equal("abc123", found?.VideoId);
        Assert.Equal("Clutch ace", found?.Title);
        Assert.Equal(new Uri("https://youtu.be/abc123"), found?.WatchUri);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Unfinished_or_failed_uploads_are_not_remembered()
    {
        // Arrange
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        UploadJob job = _queue.Enqueue(clip, s_metadata);

        // Act
        _queue.Update(job with { State = UploadState.Uploading, Progress = 0.5 });
        _queue.Update(job with { State = UploadState.Failed, Error = "Quota exceeded" });

        // Assert
        Assert.Null(history.Find(clip, 100));
    }

    [Fact]
    public void History_survives_removing_the_job_and_restarting()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory first = CreateHistory(databasePath);
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123" });
        _queue.Remove(job.Id);

        // Act
        UploadHistory second = CreateHistory(databasePath);

        // Assert
        Assert.NotNull(first.Find(clip, 100));
        Assert.Equal("abc123", second.Find(clip, 100)?.VideoId);
    }

    [Fact]
    public void Uploads_finished_before_the_history_existed_are_taken_from_the_upload_list()
    {
        // Arrange
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "old1" });

        // Act
        UploadHistory history = CreateHistory();

        // Assert
        Assert.Equal("old1", history.Find(clip, 100)?.VideoId);
    }

    [Fact]
    public void Moved_file_is_found_by_name_and_size_but_a_changed_file_is_not()
    {
        // Arrange
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123" });
        string movedPath = Path.Combine(_directory, "Other folder", "clip.mp4");

        // Act
        UploadRecord? moved = history.Find(movedPath, 100);
        UploadRecord? changed = history.Find(clip, 250);

        // Assert
        Assert.Equal("abc123", moved?.VideoId);
        Assert.Null(changed);
    }

    [Fact]
    public void Rename_in_ClipGoblin_keeps_the_mark_also_after_a_restart()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory(databasePath);
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123" });
        string renamed = Path.Combine(_directory, "Clutch ace.mp4");

        // Act
        history.MovePath(clip, renamed);
        UploadHistory reopened = CreateHistory(databasePath);

        // Assert
        Assert.Equal("abc123", history.Find(renamed, 100)?.VideoId);
        Assert.Equal("abc123", reopened.Find(renamed, 100)?.VideoId);
    }

    [Fact]
    public void Video_deleted_on_the_channel_is_gone_and_stays_gone_after_a_restart()
    {
        // Arrange: uploaded yesterday, still in the upload list.
        string databasePath = Path.Combine(_directory, "library.db");
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123", CreatedAt = DateTimeOffset.Now.AddDays(-1) });
        UploadHistory history = CreateHistory(databasePath);
        int changes = 0;
        history.Changed += (_, _) => changes++;

        // Act
        history.ApplyChannel([]);
        UploadHistory reopened = CreateHistory(databasePath);

        // Assert
        Assert.Null(history.Find(clip, 100));
        Assert.Null(reopened.Find(clip, 100));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Fresh_upload_not_listed_yet_comes_back_once_YouTube_lists_it()
    {
        // Arrange: just uploaded; YouTube can take a moment to list a new upload.
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123" });

        // Act: one check before YouTube lists it, one after.
        history.ApplyChannel([]);
        UploadRecord? beforeListed = history.Find(clip, 100);
        history.ApplyChannel([new ChannelVideo("abc123", "Clutch ace", DateTimeOffset.Now, FileName: null, FileSizeBytes: null)]);

        // Assert: the channel decides, and the tag follows it both ways.
        Assert.Null(beforeListed);
        Assert.Equal("abc123", history.Find(clip, 100)?.VideoId);
    }

    [Fact]
    public void Video_uploaded_elsewhere_and_deleted_soon_after_is_gone_at_once()
    {
        // Arrange: uploaded in YouTube Studio ten minutes ago; ClipGoblin found it in the channel list.
        string clip = CreateFile("Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        history.ApplyChannel([new ChannelVideo("web1", "Studio upload", DateTimeOffset.Now.AddMinutes(-10), Path.GetFileName(clip), 100)]);

        // Act: deleted in YouTube Studio; the next check no longer lists it.
        history.ApplyChannel([]);

        // Assert: no grace period, it was listed already.
        Assert.Null(history.Find(clip, 100));
    }

    [Fact]
    public void Video_uploaded_elsewhere_is_found_by_its_file_name_and_size()
    {
        // Arrange
        string clip = CreateFile("Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        ChannelVideo video = new("web1", "Uploaded in the browser", DateTimeOffset.Now.AddDays(-2), Path.GetFileName(clip), 100);

        // Act
        history.ApplyChannel([video]);

        // Assert
        Assert.Equal("web1", history.Find(clip, 100)?.VideoId);
        Assert.Null(history.Find(clip, 250));
    }

    [Fact]
    public void Video_that_shows_up_again_is_no_longer_gone()
    {
        // Arrange
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        history.Remember(new UploadRecord(clip, 100, "abc123", "Clutch ace", DateTimeOffset.Now.AddDays(-1)));
        history.ApplyChannel([]);

        // Act
        history.ApplyChannel([new ChannelVideo("abc123", "Clutch ace", DateTimeOffset.Now.AddDays(-1), FileName: null, FileSizeBytes: null)]);

        // Assert
        Assert.Equal("abc123", history.Find(clip, 100)?.VideoId);
    }

    [Fact]
    public void Forget_deletes_the_history_and_finished_jobs_but_keeps_running_uploads()
    {
        // Arrange: one upload done, one found on the channel, one still running.
        string databasePath = Path.Combine(_directory, "library.db");
        string done = CreateFile("done.mp4", sizeBytes: 100);
        string elsewhere = CreateFile("elsewhere.mp4", sizeBytes: 200);
        string running = CreateFile("running.mp4", sizeBytes: 300);
        UploadHistory history = CreateHistory(databasePath);
        UploadJob doneJob = _queue.Enqueue(done, s_metadata);
        _queue.Update(doneJob with { State = UploadState.Completed, VideoId = "abc123" });
        history.ApplyChannel([new ChannelVideo("web1", "Elsewhere", DateTimeOffset.Now.AddDays(-2), "elsewhere.mp4", 200)]);
        UploadJob runningJob = _queue.Enqueue(running, s_metadata);
        _queue.Update(runningJob with { State = UploadState.Uploading, Progress = 0.5 });
        int changes = 0;
        history.Changed += (_, _) => changes++;

        // Act
        history.Forget();
        UploadHistory reopened = CreateHistory(databasePath);

        // Assert
        Assert.Null(history.Find(done, 100));
        Assert.Null(history.Find(elsewhere, 200));
        Assert.Null(reopened.Find(done, 100));
        Assert.Null(reopened.Find(elsewhere, 200));
        Assert.Equal([runningJob.Id], _queue.Jobs.Select(job => job.Id));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Upload_the_channel_has_not_confirmed_for_30_days_is_dropped_at_startup()
    {
        // Arrange: uploaded 31 days ago, never checked against the channel (no read access).
        string databasePath = Path.Combine(_directory, "library.db");
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        string recent = CreateFile("recent.mp4", sizeBytes: 200);
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "old1", CreatedAt = _clock.Now.AddDays(-31) });
        string removedJob = CreateFile("removed.mp4", sizeBytes: 300);
        UploadHistory history = CreateHistory(databasePath, _clock);
        history.Remember(new UploadRecord(removedJob, 300, "old2", "Job already removed", _clock.Now.AddDays(-31)));
        history.Remember(new UploadRecord(recent, 200, "new1", "Recent", _clock.Now.AddDays(-29)));

        // Act
        UploadHistory reopened = CreateHistory(databasePath, _clock);

        // Assert: the old uploads are gone from the history and the upload list, the recent one stays.
        Assert.Null(reopened.Find(clip, 100));
        Assert.Null(reopened.Find(removedJob, 300));
        Assert.Empty(_queue.Jobs);
        Assert.Equal("new1", reopened.Find(recent, 200)?.VideoId);
    }

    [Fact]
    public void Channel_check_keeps_old_uploads_for_another_30_days()
    {
        // Arrange: uploaded two months ago, still on the channel today.
        string databasePath = Path.Combine(_directory, "library.db");
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory(databasePath, _clock);
        history.Remember(new UploadRecord(clip, 100, "abc123", "Clutch ace", _clock.Now.AddDays(-60)));
        history.ApplyChannel([new ChannelVideo("abc123", "Clutch ace", _clock.Now.AddDays(-60), FileName: null, FileSizeBytes: null)]);

        // Act
        _clock.Now = _clock.Now.AddDays(29);
        UploadHistory afterFourWeeks = CreateHistory(databasePath, _clock);
        _clock.Now = _clock.Now.AddDays(2);
        UploadHistory afterAMonth = CreateHistory(databasePath, _clock);

        // Assert
        Assert.Equal("abc123", afterFourWeeks.Find(clip, 100)?.VideoId);
        Assert.Null(afterAMonth.Find(clip, 100));
    }

    private UploadHistory CreateHistory(string? databasePath = null, TimeProvider? timeProvider = null)
    {
        var database = new LibraryDatabase(databasePath ?? Path.Combine(_directory, "library.db"));
        _databases.Add(database);
        return new UploadHistory(database, _queue, timeProvider);
    }

    private string CreateFile(string name, int sizeBytes)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, new byte[sizeBytes]);
        return path;
    }
}
