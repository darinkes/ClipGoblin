using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core;
using ClipGoblin.Core.Tags;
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
        TagChip chip = Assert.Single(library.Recordings[0].Tags);
        Assert.Equal(BuiltInTags.OnYouTube.Id, chip.Tag.Id);
        Assert.Equal("On YouTube as \"Clutch ace\"", chip.ToolTip);
        Assert.True(library.IsSelectionOnYouTube);
        Assert.Equal([new Uri("https://youtu.be/abc123")], _dialogs.OpenedPages);
    }

    [Fact]
    public async Task Copying_the_YouTube_link_puts_the_short_link_on_the_clipboard()
    {
        // Arrange
        CreateVideo("clip.mp4", sizeBytes: 32);
        RememberUpload("clip.mp4", sizeBytes: 32, "abc123", "Clutch ace");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);

        // Act: not awaited, so the confirmation is still showing.
        library.CopyYouTubeLinkCommand.Execute(null);

        // Assert
        Assert.Equal(["https://youtu.be/abc123"], _dialogs.CopiedTexts);
        Assert.Equal("YouTube link copied", library.SelectionSummary);
    }

    [Fact]
    public async Task Copying_the_YouTube_link_needs_an_uploaded_recording()
    {
        // Arrange
        CreateVideo("clip.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.SelectedRecordings.Add(library.Recordings[0]);

        // Assert
        Assert.False(library.CopyYouTubeLinkCommand.CanExecute(null));
    }

    [Fact]
    public async Task Upload_finished_while_the_library_is_open_marks_the_card()
    {
        // Arrange
        CreateVideo("clip.mp4", sizeBytes: 32);
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        bool taggedBefore = library.Recordings[0].HasTag(BuiltInTags.OnYouTube.Id);

        // Act
        RememberUpload("clip.mp4", sizeBytes: 32, "abc123", "Clutch ace");

        // Assert
        Assert.False(taggedBefore);
        Assert.True(library.Recordings[0].HasTag(BuiltInTags.OnYouTube.Id));
        Assert.Equal(["On YouTube"], library.TagGroups.Select(group => group.Name));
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
    public async Task Removing_the_YouTube_tag_drops_the_old_link_and_the_duplicate_warning()
    {
        // Arrange: uploaded with ClipGoblin, then deleted on YouTube.
        CreateVideo("clip.mp4", sizeBytes: 32);
        RememberUpload("clip.mp4", sizeBytes: 32, "abc123", "Clutch ace");
        LibraryViewModel library = CreateLibrary(youTubeAvailable: true);
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        int requested = 0;
        library.UploadRequested += _ => requested++;

        // Act
        library.SelectionTags.Single(option => option.Tag.Id == BuiltInTags.OnYouTube.Id).IsChecked = false;
        await library.UploadToYouTubeCommand.ExecuteAsync(null);

        // Assert
        Assert.False(library.IsSelectionOnYouTube);
        Assert.False(library.OpenOnYouTubeCommand.CanExecute(null));
        Assert.Empty(_dialogs.Confirmations);
        Assert.Equal(1, requested);
    }

    [Fact]
    public async Task Channel_check_removes_the_tag_of_a_video_deleted_on_YouTube()
    {
        // Arrange: uploaded two days ago, since deleted on the channel.
        CreateVideo("clip.mp4", sizeBytes: 32);
        string path = Path.Combine(_services.SessionReplayFolder!, "clip.mp4");
        _services.UploadHistory.Remember(new UploadRecord(path, 32, "abc123", "Clutch ace", DateTimeOffset.Now.AddDays(-2)));
        var channel = new FakeChannelReader();
        channel.Videos.Add(new ChannelVideo("abc123", "Clutch ace", DateTimeOffset.Now.AddDays(-2), FileName: null, FileSizeBytes: null));
        LibraryViewModel library = CreateLibrary(youTubeAvailable: true, channel);

        // The scan checks the channel by itself; the video is still there then.
        await library.RefreshCommand.ExecuteAsync(null);
        bool taggedBefore = library.Recordings[0].HasTag(BuiltInTags.OnYouTube.Id);

        // Act
        channel.Videos.Clear();
        await library.CheckChannelAsync(force: true);

        // Assert
        Assert.True(taggedBefore);
        Assert.False(library.Recordings[0].HasTag(BuiltInTags.OnYouTube.Id));
        Assert.StartsWith("Channel checked at", library.ChannelStatusText);
    }

    [Fact]
    public async Task Tag_in_the_sidebar_filters_and_clearing_it_shows_everything()
    {
        // Arrange
        CreateVideo(@"Fortnite\Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4");
        CreateVideo("uploaded.mp4", sizeBytes: 32);
        RememberUpload("uploaded.mp4", sizeBytes: 32, "abc123", "Clutch ace");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        List<string> tagsInSidebar = [.. library.TagGroups.Select(group => $"{group.Name} {group.Count}")];
        library.SelectedTagGroup = library.TagGroups.Single(group => group.Tag.Id == BuiltInTags.Replay.Id);
        List<string> replays = [.. library.Recordings.Select(item => item.FileName)];
        library.SelectedTagGroup = null;

        // Assert
        Assert.Equal(["Replay 1", "On YouTube 1"], tagsInSidebar);
        Assert.Equal(["Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4"], replays);
        Assert.Equal(2, library.Recordings.Count);
    }

    [Fact]
    public async Task Tags_can_be_added_and_removed_on_the_selection_also_built_in_ones()
    {
        // Arrange
        CreateVideo(@"Fortnite\Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        RecordingViewModel replay = library.Recordings[0];
        library.SelectedRecordings.Add(replay);

        // Act: uploaded elsewhere, and not really worth calling a replay.
        library.SelectionTags.Single(option => option.Tag.Id == BuiltInTags.OnYouTube.Id).IsChecked = true;
        library.SelectionTags.Single(option => option.Tag.Id == BuiltInTags.Replay.Id).IsChecked = false;

        // Assert
        Assert.Equal(["On YouTube"], replay.Tags.Select(chip => chip.Name));
        Assert.Equal(["On YouTube 1"], library.TagGroups.Select(group => $"{group.Name} {group.Count}"));
        Assert.False(library.IsSelectionOnYouTube);
    }

    [Fact]
    public async Task Game_sort_keeps_the_newest_recording_of_a_game_first()
    {
        // Arrange
        CreateVideo(@"Fortnite\Fortnite 2026.11.20 - 10.00.00.01.DVR.mp4");
        CreateVideo(@"Apex Legends\Apex Legends 2026.11.10 - 10.00.00.01.DVR.mp4");
        CreateVideo(@"Fortnite\Fortnite 2026.11.25 - 10.00.00.01.DVR.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.SortByCommand.Execute(DetailsColumn.Game);
        List<string> ascending = [.. library.Recordings.Select(item => item.FileName)];
        library.SortByCommand.Execute(DetailsColumn.Game);

        // Assert
        Assert.Equal(
            ["Apex Legends 2026.11.10 - 10.00.00.01.DVR.mp4", "Fortnite 2026.11.25 - 10.00.00.01.DVR.mp4", "Fortnite 2026.11.20 - 10.00.00.01.DVR.mp4"],
            ascending);
        Assert.Equal("Fortnite", library.Recordings[0].Game);
        Assert.Equal("▼", library.GameSortGlyph);
    }

    [Fact]
    public async Task Changed_tag_colour_shows_on_the_cards()
    {
        // Arrange
        CreateVideo(@"Fortnite\Fortnite 2026.11.29 - 10.00.00.01.DVR.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);

        // Act
        library.TagSettings.Single(setting => setting.Tag.Id == BuiltInTags.Replay.Id).Color = TagColor.Purple;

        // Assert
        Assert.Equal(TagColor.Purple, Assert.Single(library.Recordings[0].Tags).Color);
        Assert.Equal(BuiltInTags.All.Count, library.TagSettings.Count);
    }

    [Fact]
    public async Task New_tag_from_the_tag_menu_goes_onto_the_selection()
    {
        // Arrange
        CreateVideo("a.mp4");
        CreateVideo("b.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);

        // Act
        library.NewTagName = "Funny";
        library.CreateTagCommand.Execute(null);

        // Assert
        Assert.Equal(["Funny"], library.Recordings[0].Tags.Select(chip => chip.Name));
        Assert.Empty(library.Recordings[1].Tags);
        Assert.Equal("", library.NewTagName);
        Assert.Contains(library.TagSettings, setting => setting.Name == "Funny" && setting.IsEditable);
        Assert.Equal(["Funny 1"], library.TagGroups.Select(group => $"{group.Name} {group.Count}"));
    }

    [Fact]
    public async Task Tag_filter_stays_when_its_last_recording_loses_the_tag()
    {
        // Arrange: filtered by a tag only one recording has.
        CreateVideo("a.mp4");
        CreateVideo("b.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        library.NewTagName = "Funny";
        library.CreateTagCommand.Execute(null);
        library.SelectedTagGroup = library.TagGroups.Single(group => group.Name == "Funny");

        // Act: the tag comes off, as when a video is deleted on YouTube.
        library.SelectionTags.Single(option => option.Name == "Funny").IsChecked = false;

        // Assert: the filter is still on and says that nothing has the tag any more.
        Assert.Equal("Funny", library.SelectedTagGroup?.Name);
        Assert.Contains(library.TagGroups, group => group.Name == "Funny" && group.Count == 0);
        Assert.Empty(library.Recordings);
        Assert.True(library.HasNoMatches);
        Assert.Equal("No recordings tagged \"Funny\" here.", library.NoMatchesText);
    }

    [Fact]
    public async Task Clearing_the_filter_drops_a_tag_no_recording_has()
    {
        // Arrange: the filtered tag has lost its last recording.
        CreateVideo("a.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        library.NewTagName = "Funny";
        library.CreateTagCommand.Execute(null);
        library.SelectedTagGroup = library.TagGroups.Single(group => group.Name == "Funny");
        library.SelectionTags.Single(option => option.Name == "Funny").IsChecked = false;

        // Act
        library.SelectedTagGroup = null;

        // Assert
        Assert.DoesNotContain(library.TagGroups, group => group.Name == "Funny");
        Assert.Single(library.Recordings);
    }

    [Fact]
    public async Task User_tag_can_be_renamed_and_deleted_in_the_settings_after_asking()
    {
        // Arrange
        CreateVideo("a.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        library.NewTagName = "Funny";
        library.CreateTagCommand.Execute(null);

        // Act
        library.TagSettings.Single(setting => setting.Name == "Funny").Name = "Clutch";
        bool renamed = library.Recordings[0].HasTag(library.TagSettings.Single(setting => setting.Name == "Clutch").Tag.Id);
        _dialogs.ConfirmAnswer = true;
        await library.TagSettings.Single(setting => setting.Name == "Clutch").DeleteCommand.ExecuteAsync(null);

        // Assert
        Assert.True(renamed);
        Assert.Contains("It comes off 1 recording.", Assert.Single(_dialogs.Confirmations));
        Assert.Empty(library.Recordings[0].Tags);
        Assert.Equal(BuiltInTags.All.Count, library.TagSettings.Count);
        Assert.False(library.TagSettings.Single(setting => setting.Tag.Id == BuiltInTags.Replay.Id).DeleteCommand.CanExecute(null));
    }

    [Fact]
    public async Task Sidebar_shows_the_first_tags_until_asked_for_all()
    {
        // Arrange: seven tags in use.
        CreateVideo("a.mp4");
        LibraryViewModel library = CreateLibrary();
        await library.RefreshCommand.ExecuteAsync(null);
        library.SelectedRecordings.Add(library.Recordings[0]);
        foreach (string name in (string[])["A", "B", "C", "D", "E", "F", "G"])
        {
            library.NewTagName = name;
            library.CreateTagCommand.Execute(null);
        }

        // Act
        int collapsed = library.TagGroups.Count;
        string collapsedText = library.ShowAllTagsText;
        library.ToggleShowAllTagsCommand.Execute(null);

        // Assert
        Assert.Equal(6, collapsed);
        Assert.Equal("Show all 7", collapsedText);
        Assert.Equal(7, library.TagGroups.Count);
        Assert.Equal("Show fewer", library.ShowAllTagsText);
    }

    [Fact]
    public async Task Refresh_button_checks_the_channel_even_right_after_a_check()
    {
        // Arrange
        CreateVideo("clip.mp4", sizeBytes: 32);
        string path = Path.Combine(_services.SessionReplayFolder!, "clip.mp4");
        _services.UploadHistory.Remember(new UploadRecord(path, 32, "abc123", "Clutch ace", DateTimeOffset.Now.AddDays(-2)));
        var channel = new FakeChannelReader();
        channel.Videos.Add(new ChannelVideo("abc123", "Clutch ace", DateTimeOffset.Now.AddDays(-2), FileName: null, FileSizeBytes: null));
        LibraryViewModel library = CreateLibrary(youTubeAvailable: true, channel);
        await library.RefreshCommand.ExecuteAsync(null);

        // Act: deleted on YouTube a moment later, well within the ten minutes.
        channel.Videos.Clear();
        await library.RefreshNowCommand.ExecuteAsync(null);

        // Assert
        Assert.False(library.Recordings[0].HasTag(BuiltInTags.OnYouTube.Id));
    }

    private LibraryViewModel CreateLibrary(bool youTubeAvailable = false, IChannelReader? channel = null)
    {
        var mediaLoader = new MediaLoader(_services, new InlineUiDispatcher());
        IYouTubeAccount? account = youTubeAvailable ? new FakeYouTubeAccount { IsSignedIn = true } : null;
        var youTube = new YouTubeAccountViewModel(account, _ => { });
        var library = new LibraryViewModel(
            _services, mediaLoader, _dialogs, new InlineUiDispatcher(), youTube, uploads: null, TimeSpan.FromMilliseconds(200))
        {
            ChannelReader = channel,
        };
        _libraries.Add(library);
        return library;
    }

    /// <summary>A channel that holds exactly the videos the test puts in.</summary>
    private sealed class FakeChannelReader : IChannelReader
    {
        public List<ChannelVideo> Videos { get; } = [];

        public Task<IReadOnlyList<ChannelVideo>> GetVideosAsync(CancellationToken cancellationToken)
        {
            return Task.FromResult<IReadOnlyList<ChannelVideo>>([.. Videos]);
        }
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

        public List<string> CopiedTexts { get; } = [];

        public Task CopyToClipboardAsync(string text)
        {
            CopiedTexts.Add(text);
            return Task.CompletedTask;
        }
    }
}
