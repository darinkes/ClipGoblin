using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

/// <summary>Cards or details list, card size and the sorting column headers of the library.</summary>
public sealed class LibraryViewTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipgoblin-view").FullName;
    private readonly AppServices _services;

    public LibraryViewTests()
    {
        _services = new AppServices(new AppPaths(Path.Combine(_root, "data")))
        {
            SessionReplayFolder = Path.Combine(_root, "videos"),
        };
    }

    public void Dispose()
    {
        _services.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Starts_with_cards_of_the_usual_size()
    {
        LibraryViewModel library = CreateLibrary();

        Assert.True(library.IsCardsLayout);
        Assert.False(library.IsDetailsLayout);
        Assert.Equal(256, library.CardWidth);
        Assert.Equal(144, library.ThumbnailHeight);
    }

    [Fact]
    public void Layout_and_card_size_are_remembered_in_the_settings()
    {
        // Arrange
        _services.Settings.LibraryLayout = LibraryLayout.Details;
        _services.Settings.CardWidth = 320;

        // Act
        LibraryViewModel library = CreateLibrary();
        bool startedAsDetails = library.IsDetailsLayout;
        double startWidth = library.CardWidth;
        library.ShowCardsCommand.Execute(null);
        library.CardWidth = 300;

        // Assert
        Assert.True(startedAsDetails);
        Assert.Equal(320, startWidth);
        Assert.Equal(LibraryLayout.Cards, _services.Settings.LibraryLayout);
        Assert.Equal(300, _services.Settings.CardWidth);
    }

    [Fact]
    public void View_settings_survive_saving_and_loading()
    {
        string path = Path.Combine(_root, "settings.json");

        SettingsStore.Save(path, new AppSettings { LibraryLayout = LibraryLayout.Details, CardWidth = 212 });
        AppSettings loaded = SettingsStore.Load(path);

        Assert.Equal(LibraryLayout.Details, loaded.LibraryLayout);
        Assert.Equal(212, loaded.CardWidth);
    }

    [Theory]
    [InlineData(1000, 400)]
    [InlineData(10, 180)]
    [InlineData(250.4, 250)]
    [InlineData(double.NaN, 256)]
    public void Card_width_stays_within_its_range(double requested, double expected)
    {
        LibraryViewModel library = CreateLibrary();

        library.CardWidth = requested;

        Assert.Equal(expected, library.CardWidth);
        Assert.Equal(expected, _services.Settings.CardWidth);
    }

    [Fact]
    public void Mouse_wheel_steps_resize_the_cards_and_keep_16_to_9_thumbnails()
    {
        LibraryViewModel library = CreateLibrary();

        library.ResizeCards(2);
        double grown = library.CardWidth;
        library.ResizeCards(-50);

        Assert.Equal(296, grown);
        Assert.Equal(LibraryViewModel.MinCardWidth, library.CardWidth);
        Assert.Equal(101, library.ThumbnailHeight);
    }

    [Fact]
    public void Clicking_the_active_layout_again_keeps_it_checked()
    {
        LibraryViewModel library = CreateLibrary();
        List<string?> changed = [];
        library.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        library.ShowCardsCommand.Execute(null);

        Assert.True(library.IsCardsLayout);
        Assert.Contains(nameof(LibraryViewModel.IsCardsLayout), changed);
    }

    [Theory]
    [InlineData(DetailsColumn.Title, SortOrder.NameAscending, SortOrder.NameDescending)]
    [InlineData(DetailsColumn.Game, SortOrder.GameAscending, SortOrder.GameDescending)]
    [InlineData(DetailsColumn.Length, SortOrder.Longest, SortOrder.Shortest)]
    [InlineData(DetailsColumn.Size, SortOrder.Largest, SortOrder.Smallest)]
    public void Every_column_header_sorts_and_a_second_click_turns_the_order_round(
        DetailsColumn column, SortOrder firstClick, SortOrder secondClick)
    {
        LibraryViewModel library = CreateLibrary();

        library.SortByCommand.Execute(column);
        SortOption first = library.SelectedSort;
        library.SortByCommand.Execute(column);

        Assert.Equal(firstClick, first.Order);
        Assert.Equal(secondClick, library.SelectedSort.Order);
        Assert.Contains(first, library.SortOptions);
        Assert.Contains(library.SelectedSort, library.SortOptions);
    }

    [Fact]
    public void Date_header_switches_between_newest_and_oldest()
    {
        LibraryViewModel library = CreateLibrary();
        library.SortByCommand.Execute(DetailsColumn.Size);

        library.SortByCommand.Execute(DetailsColumn.Date);
        SortOrder first = library.SelectedSort.Order;
        library.SortByCommand.Execute(DetailsColumn.Date);
        SortOrder second = library.SelectedSort.Order;
        library.SortByCommand.Execute(DetailsColumn.Date);

        Assert.Equal(SortOrder.Newest, first);
        Assert.Equal(SortOrder.Oldest, second);
        Assert.Equal(SortOrder.Newest, library.SelectedSort.Order);
    }

    [Fact]
    public void Only_the_sorting_column_shows_an_arrow_in_its_direction()
    {
        LibraryViewModel library = CreateLibrary();
        string newest = library.DateSortGlyph;
        List<string?> changed = [];
        library.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        library.SelectedSort = library.SortOptions.Single(option => option.Order == SortOrder.Oldest);

        Assert.Equal("▼", newest);
        Assert.Equal("▲", library.DateSortGlyph);
        Assert.Equal("", library.TitleSortGlyph);
        Assert.Equal("", library.LengthSortGlyph);
        Assert.Equal("", library.SizeSortGlyph);
        Assert.Contains(nameof(LibraryViewModel.DateSortGlyph), changed);
    }

    [Fact]
    public void Details_row_leaves_the_resolution_empty_until_the_file_is_probed()
    {
        var recording = new RecordingViewModel(LibraryScanner.FromFile(_root, CreateFile(@"Fortnite\Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4")));
        string before = recording.ResolutionText;

        recording.Info = new MediaInfo(DurationSeconds: 30, Width: 1920, Height: 1080, FramesPerSecond: 60, VideoCodec: "h264", AudioTracks: 2);

        Assert.Equal("", before);
        Assert.Equal("1080p", recording.ResolutionText);
        Assert.Equal("Fortnite", recording.Game);
        Assert.NotEmpty(recording.DateText);
        Assert.NotEmpty(recording.SizeText);
    }

    private FileInfo CreateFile(string relativePath)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[16]);
        return new FileInfo(path);
    }

    private LibraryViewModel CreateLibrary()
    {
        var mediaLoader = new MediaLoader(_services, new InlineUiDispatcher());
        var youTube = new YouTubeAccountViewModel(null, _ => { });
        return new LibraryViewModel(_services, mediaLoader, new ThrowingDialogs(), new InlineUiDispatcher(), youTube, uploads: null);
    }

    /// <summary>None of these tests opens a dialog.</summary>
    private sealed class ThrowingDialogs : IDialogService
    {
        public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDestructive) => throw new NotSupportedException();

        public Task<string?> PromptAsync(string title, string message, string initialText) => throw new NotSupportedException();

        public Task<string?> PickFolderAsync(string title, string? startPath) => throw new NotSupportedException();

        public Task ShowErrorAsync(string title, string message) => throw new NotSupportedException();

        public Task ShowExportClipAsync(ExportClipViewModel exportClip) => throw new NotSupportedException();

        public Task<bool> ShowUploadAsync(UploadDialogViewModel upload) => throw new NotSupportedException();

        public void OpenInBrowser(Uri uri) => throw new NotSupportedException();

        public Task CopyToClipboardAsync(string text) => throw new NotSupportedException();
    }
}
