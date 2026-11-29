using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

/// <summary>Library states the user sees before and after a scan; runs on a real (temporary) folder.</summary>
public sealed class LibraryViewModelTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipgoblin-library").FullName;
    private readonly AppServices _services;
    private readonly List<LibraryViewModel> _libraries = [];
    private readonly TestDialogs _dialogs = new();

    public LibraryViewModelTests()
    {
        _services = new AppServices(new AppPaths(Path.Combine(_root, "data")))
        {
            SessionReplayFolder = Path.Combine(_root, "videos"),
        };
        Directory.CreateDirectory(_services.SessionReplayFolder);
    }

    public void Dispose()
    {
        // Thumbnails keep loading in the background after a refresh and use the database;
        // deleting the folder under them fails, so wait until every library is done.
        foreach (LibraryViewModel library in _libraries)
        {
            library.Dispose();
            SpinWait.SpinUntil(() => !library.RefreshCommand.IsRunning && !library.IsLoadingMedia, TimeSpan.FromSeconds(30));
        }

        _services.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task Empty_folder_shows_the_empty_state_only_after_scanning()
    {
        // Arrange
        LibraryViewModel library = CreateLibrary();
        bool emptyBeforeScan = library.IsLibraryEmpty;

        // Act
        await library.RefreshCommand.ExecuteAsync(null);

        // Assert
        Assert.False(emptyBeforeScan);
        Assert.True(library.IsLibraryEmpty);
        Assert.False(library.HasNoMatches);
    }

    [Fact]
    public async Task Search_without_results_says_so_and_can_be_cleared()
    {
        // Arrange
        CreateVideo(@"Fortnite\Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.SearchText = "zzzz";
        bool noMatches = library.HasNoMatches;
        string text = library.NoMatchesText;
        library.ClearSearchCommand.Execute(null);

        // Assert
        Assert.True(noMatches);
        Assert.Equal("Nothing matches \"zzzz\".", text);
        Assert.False(library.HasNoMatches);
        Assert.Single(library.Recordings);
    }

    [Fact]
    public async Task Without_a_selection_the_action_bar_explains_how_to_start()
    {
        // Arrange
        CreateVideo("clip.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.SelectedRecordings.Add(library.Recordings[0]);
        string withSelection = library.SelectionSummary;
        library.SelectedRecordings.Clear();

        // Assert
        Assert.StartsWith("1 recording selected", withSelection);
        Assert.Equal("Double-click a recording to watch it and cut clips.", library.SelectionSummary);
    }

    [Fact]
    public async Task Play_button_on_a_card_selects_only_that_recording_and_plays_it()
    {
        // Arrange
        CreateVideo("a.mp4");
        CreateVideo("b.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        RecordingViewModel? played = null;
        library.PlayRequested += item => played = item;

        // Act
        library.PlayRecordingCommand.Execute(library.Recordings[1]);

        // Assert
        Assert.Same(library.Recordings[1], played);
        Assert.Equal([library.Recordings[1]], library.SelectedRecordings);
    }

    [Fact]
    public async Task Session_folder_is_labelled_as_such()
    {
        // Arrange
        LibraryViewModel library = CreateLibrary();

        // Act
        await library.RefreshCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal("Only for this session (--folder)", library.FolderSourceText);
    }

    [Fact]
    public async Task Loading_progress_counts_up_and_disappears_when_done()
    {
        // Arrange: the files aren't real videos, so loading fails; failed files must still count.
        CreateVideo("one.mp4");
        CreateVideo("two.mp4");
        LibraryViewModel library = CreateLibrary();
        List<string?> shownTexts = [];
        var finished = new TaskCompletionSource();
        library.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(LibraryViewModel.LoadingText))
            {
                return;
            }

            lock (shownTexts)
            {
                shownTexts.Add(library.LoadingText);
            }

            if (library.LoadingText is null)
            {
                finished.TrySetResult();
            }
        };

        // Act
        await library.RefreshCommand.ExecuteAsync(null);
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal("Loading thumbnails 0 / 2", shownTexts[0]);
        Assert.Null(shownTexts[^1]);
        Assert.False(library.IsLoadingMedia);
    }

    [Fact]
    public async Task Recordings_without_a_game_are_listed_last()
    {
        // Arrange: the OBS recording is the biggest, which alone would put it first.
        CreateVideo(@"Fortnite\Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4");
        CreateVideo("2020-04-03 15-41-48.mkv", sizeBytes: 4096);
        LibraryViewModel library = CreateLibrary();

        // Act
        await library.RefreshCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(["All recordings", "Fortnite", "Other recordings"], library.Games.Select(game => game.Name));
    }

    [Fact]
    public async Task New_recordings_appear_without_refreshing_and_keep_the_selection()
    {
        // Arrange
        CreateVideo(@"Fortnite\Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        RecordingViewModel selected = library.Recordings[0];
        library.SelectedRecordings.Add(selected);

        // Act: a new replay lands in the folder, as when NVIDIA saves one.
        CreateVideo(@"Fortnite\Fortnite 2023.04.06 - 20.00.00.02.DVR.mp4");
        bool appeared = SpinWait.SpinUntil(
            () => library.Recordings.Count == 2 && !library.RefreshCommand.IsRunning, TimeSpan.FromSeconds(15));

        // Assert: the existing card is the same object, so it stays selected and keeps its thumbnail.
        Assert.True(appeared);
        Assert.Contains(selected, library.Recordings);
        Assert.Equal([selected], library.SelectedRecordings);
    }

    [Fact]
    public async Task Uploaded_recording_is_marked_and_opens_on_YouTube()
    {
        // Arrange
        CreateVideo("clip.mp4", sizeBytes: 32);
        RememberUpload("clip.mp4", sizeBytes: 32, "abc123", "Clutch ace");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.SelectedRecordings.Add(library.Recordings[0]);
        library.OpenOnYouTubeCommand.Execute(null);

        // Assert
        Assert.True(library.Recordings[0].IsOnYouTube);
        Assert.Equal("On YouTube as \"Clutch ace\"", library.Recordings[0].YouTubeText);
        Assert.True(library.IsSelectionOnYouTube);
        Assert.Equal([new Uri("https://youtu.be/abc123")], _dialogs.OpenedPages);
    }

    [Fact]
    public async Task Upload_finished_while_the_library_is_open_marks_the_card()
    {
        // Arrange
        CreateVideo("clip.mp4", sizeBytes: 32);
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        bool markedBefore = library.Recordings[0].IsOnYouTube;

        // Act
        RememberUpload("clip.mp4", sizeBytes: 32, "abc123", "Clutch ace");

        // Assert
        Assert.False(markedBefore);
        Assert.True(library.Recordings[0].IsOnYouTube);
    }

    [Fact]
    public async Task Uploading_a_recording_again_asks_first()
    {
        // Arrange
        CreateVideo("clip.mp4", sizeBytes: 32);
        RememberUpload("clip.mp4", sizeBytes: 32, "abc123", "Clutch ace");
        LibraryViewModel library = CreateLibrary(youTubeAvailable: true);
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        int requested = 0;
        library.UploadRequested += _ => requested++;

        // Act
        _dialogs.ConfirmAnswer = false;
        await library.UploadToYouTubeCommand.ExecuteAsync(null);
        _dialogs.ConfirmAnswer = true;
        await library.UploadToYouTubeCommand.ExecuteAsync(null);

        // Assert
        Assert.Equal(1, requested);
        Assert.Equal(2, _dialogs.Confirmations.Count);
        Assert.Contains("already on YouTube as \"Clutch ace\"", _dialogs.Confirmations[0]);
    }

    [Fact]
    public async Task YouTube_filter_shows_what_is_or_is_not_uploaded()
    {
        // Arrange
        CreateVideo("uploaded.mp4", sizeBytes: 32);
        CreateVideo("local.mp4", sizeBytes: 32);
        RememberUpload("uploaded.mp4", sizeBytes: 32, "abc123", "Clutch ace");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.SelectedUploadFilter = library.UploadFilters.Single(option => option.Filter == UploadFilter.OnYouTube);
        List<string> onYouTube = [.. library.Recordings.Select(item => item.FileName)];
        library.SelectedUploadFilter = library.UploadFilters.Single(option => option.Filter == UploadFilter.NotOnYouTube);
        List<string> notOnYouTube = [.. library.Recordings.Select(item => item.FileName)];

        // Assert
        Assert.Equal(["uploaded.mp4"], onYouTube);
        Assert.Equal(["local.mp4"], notOnYouTube);
    }

    private LibraryViewModel CreateLibrary(bool youTubeAvailable = false)
    {
        var mediaLoader = new MediaLoader(_services, new InlineUiDispatcher());
        IYouTubeAccount? account = youTubeAvailable ? new FakeYouTubeAccount { IsSignedIn = true } : null;
        var youTube = new YouTubeAccountViewModel(account, _ => { });
        var library = new LibraryViewModel(
            _services, mediaLoader, _dialogs, new InlineUiDispatcher(), youTube, uploads: null, TimeSpan.FromMilliseconds(200));
        _libraries.Add(library);
        return library;
    }

    private void RememberUpload(string relativePath, long sizeBytes, string videoId, string title)
    {
        string path = Path.Combine(_services.SessionReplayFolder!, relativePath);
        _services.UploadHistory.Remember(new UploadRecord(path, sizeBytes, videoId, title, DateTimeOffset.Now));
    }

    private void CreateVideo(string relativePath, int sizeBytes = 16)
    {
        string path = Path.Combine(_services.SessionReplayFolder!, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[sizeBytes]);
    }

    /// <summary>Answers confirmations as told and records opened pages; any other dialog would be a mistake.</summary>
    private sealed class TestDialogs : IDialogService
    {
        public bool ConfirmAnswer { get; set; }

        public List<string> Confirmations { get; } = [];

        public List<Uri> OpenedPages { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive)
        {
            Confirmations.Add(message);
            return Task.FromResult(ConfirmAnswer);
        }

        public Task<string?> PromptAsync(string title, string message, string initialText) => throw new NotSupportedException();

        public Task<string?> PickFolderAsync(string title, string? startPath) => throw new NotSupportedException();

        public Task ShowErrorAsync(string title, string message) => throw new NotSupportedException();

        public Task ShowExportClipAsync(ExportClipViewModel exportClip) => throw new NotSupportedException();

        public Task<bool> ShowUploadAsync(UploadDialogViewModel upload) => throw new NotSupportedException();

        public void OpenInBrowser(Uri uri) => OpenedPages.Add(uri);
    }
}
