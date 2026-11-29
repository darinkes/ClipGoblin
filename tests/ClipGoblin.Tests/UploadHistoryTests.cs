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
    public void Fresh_upload_missing_from_the_channel_list_is_not_gone_yet()
    {
        // Arrange: YouTube can take a while to list a new upload.
        string clip = CreateFile("clip.mp4", sizeBytes: 100);
        UploadHistory history = CreateHistory();
        UploadJob job = _queue.Enqueue(clip, s_metadata);
        _queue.Update(job with { State = UploadState.Completed, VideoId = "abc123" });

        // Act
        history.ApplyChannel([]);

        // Assert
        Assert.NotNull(history.Find(clip, 100));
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

    private UploadHistory CreateHistory(string? databasePath = null)
    {
        var database = new LibraryDatabase(databasePath ?? Path.Combine(_directory, "library.db"));
        _databases.Add(database);
        return new UploadHistory(database, _queue);
    }

    private string CreateFile(string name, int sizeBytes)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, new byte[sizeBytes]);
        return path;
    }
}
