using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Core.Updates;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class UpdateViewModelTests
{
    private static readonly AvailableUpdate s_newVersion = new("0.2.0", ReleaseNotesMarkdown: null);

    /// <summary>Most tests start after the first-start notice; the notice tests reset it.</summary>
    private readonly AppSettings _settings = new() { UpdateCheckNoticeSeen = true };
    private readonly FakeUpdateService _updates;
    private readonly List<Uri> _openedPages = [];
    private int _saves;
    private int _shutdowns;

    public UpdateViewModelTests()
    {
        _updates = new FakeUpdateService(() => _settings.CheckForUpdates);
    }

    [Fact]
    public async Task Startup_check_offers_a_newer_version()
    {
        // Arrange
        _updates.NextUpdate = s_newVersion;
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        await viewModel.CheckAtStartupAsync();

        // Assert
        Assert.True(viewModel.IsUpdateAvailable);
        Assert.Equal("ClipGoblin 0.2.0 is available.", viewModel.AvailableText);
        Assert.Empty(_updates.ReportedProgress);
    }

    [Fact]
    public async Task Turning_the_startup_check_off_keeps_GitHub_out_of_it_and_is_saved()
    {
        // Arrange
        _updates.NextUpdate = s_newVersion;
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        viewModel.CheckAtStartup = false;
        await viewModel.CheckAtStartupAsync();

        // Assert
        Assert.False(_settings.CheckForUpdates);
        Assert.Equal(1, _saves);
        Assert.Equal(0, _updates.Requests);
        Assert.False(viewModel.IsUpdateAvailable);
    }

    [Fact]
    public async Task Startup_check_stays_quiet_when_offline()
    {
        // Arrange
        _updates.NextError = new UpdateException("No connection");
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        await viewModel.CheckAtStartupAsync();

        // Assert
        Assert.Null(viewModel.StatusText);
        Assert.False(viewModel.IsUpdateAvailable);
    }

    [Fact]
    public async Task Manual_check_works_with_the_startup_check_off_and_says_when_up_to_date()
    {
        // Arrange
        UpdateViewModel viewModel = CreateViewModel();
        viewModel.CheckAtStartup = false;

        // Act
        await viewModel.CheckNowCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(1, _updates.Requests);
        Assert.Equal("You have the latest version.", viewModel.StatusText);
    }

    [Fact]
    public async Task Manual_check_explains_a_failure()
    {
        // Arrange
        _updates.NextError = new UpdateException("GitHub is unavailable");
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        await viewModel.CheckNowCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal("Couldn't check for updates: GitHub is unavailable", viewModel.StatusText);
    }

    [Fact]
    public async Task Agreeing_downloads_and_then_restarts_into_the_new_version()
    {
        // Arrange
        _updates.NextUpdate = s_newVersion;
        UpdateViewModel viewModel = CreateViewModel();
        await viewModel.CheckAtStartupAsync();

        // Act
        await viewModel.DownloadAndRestartCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal([0, 50, 100], _updates.ReportedProgress);
        Assert.Same(s_newVersion, _updates.Prepared);
        Assert.Equal(1, _shutdowns);
    }

    [Fact]
    public async Task Failed_download_says_so_and_does_not_restart()
    {
        // Arrange
        _updates.NextUpdate = s_newVersion;
        UpdateViewModel viewModel = CreateViewModel();
        await viewModel.CheckAtStartupAsync();
        _updates.NextError = new UpdateException("Connection lost");

        // Act
        await viewModel.DownloadAndRestartCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal("The download failed: Connection lost", viewModel.StatusText);
        Assert.Null(_updates.Prepared);
        Assert.Equal(0, _shutdowns);
        Assert.True(viewModel.IsUpdateAvailable);
    }

    [Fact]
    public async Task Updater_that_cannot_start_keeps_the_app_open_and_says_why()
    {
        // Arrange
        _updates.NextUpdate = s_newVersion;
        _updates.PrepareError = new UpdateException("Update.exe is missing");
        UpdateViewModel viewModel = CreateViewModel();
        await viewModel.CheckAtStartupAsync();

        // Act
        await viewModel.DownloadAndRestartCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal("The update couldn't be installed: Update.exe is missing", viewModel.StatusText);
        Assert.Equal(0, _shutdowns);
    }

    [Fact]
    public async Task Later_hides_the_offer_without_downloading()
    {
        // Arrange
        _updates.NextUpdate = s_newVersion;
        UpdateViewModel viewModel = CreateViewModel();
        await viewModel.CheckAtStartupAsync();

        // Act
        viewModel.LaterCommand.Execute(null);

        // Assert
        Assert.False(viewModel.IsUpdateAvailable);
        Assert.False(viewModel.DownloadAndRestartCommand.CanExecute(null));
        Assert.Empty(_updates.ReportedProgress);
    }

    [Fact]
    public void Copies_that_cannot_update_link_to_the_releases_page()
    {
        // Arrange
        _updates.CanUpdate = false;
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        viewModel.OpenReleasesPageCommand.Execute(null);

        // Assert
        Assert.False(viewModel.CanUpdate);
        Assert.Equal([new Uri("https://github.com/darinkes/ClipGoblin/releases")], _openedPages);
    }

    [Fact]
    public void Running_upload_is_mentioned_before_restarting()
    {
        // Arrange
        var queue = new FakeUploadQueue();
        var uploads = new UploadsViewModel(queue, new InlineUiDispatcher(), _openedPages.Add);
        UpdateViewModel viewModel = CreateViewModel(uploads);
        string? idleHint = viewModel.RestartHint;

        // Act
        uploads.Enqueue(@"C:\clips\clip.mp4", new VideoMetadata("Clutch", "", [], VideoPrivacy.Private));

        // Assert
        Assert.Null(idleHint);
        Assert.Equal("An upload is running. It will continue after the restart.", viewModel.RestartHint);
    }

    [Fact]
    public async Task First_start_asks_GitHub_only_after_the_notice_was_answered()
    {
        // Arrange
        _settings.UpdateCheckNoticeSeen = false;
        _updates.NextUpdate = s_newVersion;
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        await viewModel.CheckAtStartupAsync();
        int requestsBeforeAnswer = _updates.Requests;
        bool shownBeforeAnswer = viewModel.IsCheckNoticeShown;
        await viewModel.KeepCheckingCommand.ExecuteAsync(null);

        // Assert
        Assert.True(shownBeforeAnswer);
        Assert.Equal(0, requestsBeforeAnswer);
        Assert.Equal(1, _updates.Requests);
        Assert.True(viewModel.IsUpdateAvailable);
        Assert.False(viewModel.IsCheckNoticeShown);
        Assert.True(_settings.UpdateCheckNoticeSeen);
    }

    [Fact]
    public async Task Turning_checks_off_on_the_notice_keeps_GitHub_out_of_it()
    {
        // Arrange
        _settings.UpdateCheckNoticeSeen = false;
        UpdateViewModel viewModel = CreateViewModel();

        // Act
        viewModel.TurnOffChecksCommand.Execute(null);
        await viewModel.CheckAtStartupAsync();

        // Assert
        Assert.False(_settings.CheckForUpdates);
        Assert.False(viewModel.IsCheckNoticeShown);
        Assert.Equal(0, _updates.Requests);
    }

    [Fact]
    public void Copies_that_cannot_update_show_no_notice()
    {
        // Arrange
        _settings.UpdateCheckNoticeSeen = false;
        _updates.CanUpdate = false;

        // Act
        UpdateViewModel viewModel = CreateViewModel();

        // Assert
        Assert.False(viewModel.IsCheckNoticeShown);
    }

    private UpdateViewModel CreateViewModel(UploadsViewModel? uploads = null)
    {
        return new UpdateViewModel(_updates, _settings, () => _saves++, _openedPages.Add, uploads, () => _shutdowns++);
    }
}
