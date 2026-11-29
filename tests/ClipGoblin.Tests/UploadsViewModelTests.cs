using ClipGoblin.App.ViewModels;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class UploadsViewModelTests
{
    private static readonly VideoMetadata s_metadata = new("Clutch 1v4", "", ["Fortnite"], VideoPrivacy.Unlisted);

    private readonly FakeUploadQueue _queue = new();
    private readonly List<Uri> _openedPages = [];

    [Fact]
    public void Enqueued_upload_appears_first_and_counts_as_running()
    {
        // Arrange
        UploadsViewModel uploads = CreateViewModel();
        uploads.Enqueue(@"C:\clips\old.mp4", s_metadata with { Title = "Old" });

        // Act
        uploads.Enqueue(@"C:\clips\new.mp4", s_metadata);

        // Assert
        Assert.Equal(["Clutch 1v4", "Old"], uploads.Jobs.Select(job => job.Title));
        Assert.Equal(2, uploads.ActiveCount);
        Assert.Equal("Uploads (2 running)", uploads.HeaderText);
        Assert.Equal("Waiting…", uploads.Jobs[0].StatusText);
    }

    [Fact]
    public void Progress_updates_show_percent_and_time_left()
    {
        // Arrange
        UploadsViewModel uploads = CreateViewModel();
        uploads.Enqueue(@"C:\clips\clip.mp4", s_metadata);
        UploadJob job = _queue.Jobs[0];

        // Act
        _queue.Update(job with { State = UploadState.Uploading, Progress = 0.42, Remaining = TimeSpan.FromSeconds(190) });

        // Assert
        UploadJobViewModel item = Assert.Single(uploads.Jobs);
        Assert.Equal(0.42, item.Progress);
        Assert.Equal($"Uploading… {0.42:P0}, 3:10 left", item.StatusText);
    }

    [Fact]
    public void Progress_line_names_the_clip_or_counts_them()
    {
        // Arrange
        UploadsViewModel uploads = CreateViewModel();
        string? idle = uploads.ProgressText;
        uploads.Enqueue(@"C:\clips\clip.mp4", s_metadata);
        string? waiting = uploads.ProgressText;
        UploadJob job = _queue.Jobs[0];

        // Act
        _queue.Update(job with { State = UploadState.Uploading, Progress = 0.42 });
        string? single = uploads.ProgressText;
        uploads.Enqueue(@"C:\clips\other.mp4", s_metadata with { Title = "Other" });
        string? several = uploads.ProgressText;

        // Assert
        Assert.Null(idle);
        Assert.Equal("1 upload waiting", waiting);
        Assert.Equal($"Uploading \"Clutch 1v4\" · {0.42:P0}", single);
        Assert.Equal($"Uploading 2 clips · {0.42:P0}", several);
        Assert.True(uploads.IsUploading);
    }

    [Theory]
    [InlineData("notSignedIn", "Sign in to YouTube, then retry.")]
    [InlineData("quotaExceeded", "YouTube's daily upload quota for ClipGoblin is used up. Try again tomorrow.")]
    [InlineData("network", "Failed: The connection was lost.")]
    public void Failures_explain_what_to_do(string errorCode, string expected)
    {
        // Arrange
        UploadsViewModel uploads = CreateViewModel();
        uploads.Enqueue(@"C:\clips\clip.mp4", s_metadata);

        // Act
        _queue.Update(_queue.Jobs[0] with { State = UploadState.Failed, Error = "The connection was lost.", ErrorCode = errorCode });

        // Assert
        UploadJobViewModel item = Assert.Single(uploads.Jobs);
        Assert.Equal(expected, item.StatusText);
        Assert.True(item.CanRetry);
        Assert.Equal(0, uploads.ActiveCount);
    }

    [Fact]
    public void Completed_upload_opens_its_link_and_can_be_removed()
    {
        // Arrange
        UploadsViewModel uploads = CreateViewModel();
        uploads.Enqueue(@"C:\clips\clip.mp4", s_metadata);
        _queue.Update(_queue.Jobs[0] with { State = UploadState.Completed, Progress = 1, VideoId = "abc123" });
        UploadJobViewModel item = uploads.Jobs[0];

        // Act
        uploads.OpenLinkCommand.Execute(item);
        uploads.RemoveCommand.Execute(item);

        // Assert
        Assert.Equal([new Uri("https://youtu.be/abc123")], _openedPages);
        Assert.Empty(uploads.Jobs);
        Assert.False(uploads.HasJobs);
    }

    [Fact]
    public void Job_removed_from_the_queue_elsewhere_leaves_the_list()
    {
        // Arrange: signing out removes finished jobs from the queue, not through the list.
        UploadsViewModel uploads = CreateViewModel();
        uploads.Enqueue(@"C:\clips\done.mp4", s_metadata with { Title = "Done" });
        uploads.Enqueue(@"C:\clips\running.mp4", s_metadata);
        UploadJob done = _queue.Jobs[1];
        _queue.Update(done with { State = UploadState.Completed, Progress = 1, VideoId = "abc123" });

        // Act
        _queue.Remove(done.Id);

        // Assert
        Assert.Equal(["Clutch 1v4"], uploads.Jobs.Select(job => job.Title));
    }

    [Fact]
    public void Cancel_and_retry_are_passed_to_the_queue()
    {
        // Arrange
        UploadsViewModel uploads = CreateViewModel();
        uploads.Enqueue(@"C:\clips\clip.mp4", s_metadata);
        UploadJobViewModel item = uploads.Jobs[0];

        // Act
        uploads.CancelCommand.Execute(item);
        uploads.RetryCommand.Execute(item);

        // Assert
        Assert.Equal([item.Id], _queue.Cancelled);
        Assert.Equal([item.Id], _queue.Retried);
    }

    [Fact]
    public void Jobs_from_an_earlier_session_are_shown_at_start()
    {
        // Arrange
        _queue.Enqueue(@"C:\clips\left over.mp4", s_metadata);

        // Act
        UploadsViewModel uploads = CreateViewModel();

        // Assert
        Assert.Single(uploads.Jobs);
    }

    private UploadsViewModel CreateViewModel()
    {
        return new UploadsViewModel(_queue, new InlineUiDispatcher(), _openedPages.Add);
    }
}
