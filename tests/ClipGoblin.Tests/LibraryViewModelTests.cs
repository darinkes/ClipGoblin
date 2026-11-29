using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

/// <summary>Library states the user sees before and after a scan; runs on a real (temporary) folder.</summary>
public sealed class LibraryViewModelTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipgoblin-library").FullName;
    private readonly AppServices _services;
    private readonly List<LibraryViewModel> _libraries = [];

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

    private LibraryViewModel CreateLibrary()
    {
        var mediaLoader = new MediaLoader(_services, new InlineUiDispatcher());
        var youTube = new YouTubeAccountViewModel(account: null, _ => { });
        var library = new LibraryViewModel(
            _services, mediaLoader, new NoDialogs(), new InlineUiDispatcher(), youTube, uploads: null, TimeSpan.FromMilliseconds(200));
        _libraries.Add(library);
        return library;
    }

    private void CreateVideo(string relativePath, int sizeBytes = 16)
    {
        string path = Path.Combine(_services.SessionReplayFolder!, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[sizeBytes]);
    }

    /// <summary>Dialogs aren't part of these tests; any call would be a mistake.</summary>
    private sealed class NoDialogs : IDialogService
    {
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive) => throw new NotSupportedException();

        public Task<string?> PromptAsync(string title, string message, string initialText) => throw new NotSupportedException();

        public Task<string?> PickFolderAsync(string title, string? startPath) => throw new NotSupportedException();

        public Task ShowErrorAsync(string title, string message) => throw new NotSupportedException();

        public Task ShowExportClipAsync(ExportClipViewModel exportClip) => throw new NotSupportedException();

        public Task<bool> ShowUploadAsync(UploadDialogViewModel upload) => throw new NotSupportedException();

        public void OpenInBrowser(Uri uri) => throw new NotSupportedException();
    }
}
