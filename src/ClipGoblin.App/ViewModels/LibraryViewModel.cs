using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ClipGoblin.App.Resources;
using ClipGoblin.App.Services;
using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.Platform;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>Every way the library can be sorted, each column in both directions.</summary>
public enum SortOrder
{
    Newest,
    Oldest,
    Largest,
    Smallest,
    Longest,
    Shortest,
    NameAscending,
    NameDescending,
    GameAscending,
    GameDescending,
}

public sealed record SortOption(string Name, SortOrder Order);

/// <summary>
/// The library page: game and tag sidebar, searchable/sortable recording grid and file actions.
/// Watches the replay folder and rescans by itself when recordings appear, change or disappear.
/// The tag parts live in LibraryViewModel.Tags.cs.
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject, IDisposable
{
    private static readonly string s_nothingSelectedHint = LibraryStrings.NothingSelectedHint;
    private static readonly string s_linkCopiedNotice = LibraryStrings.LinkCopied;

    private readonly AppServices _services;
    private readonly MediaLoader _mediaLoader;
    private readonly IDialogService _dialogs;
    private readonly IUiDispatcher _uiDispatcher;
    private readonly TimeSpan? _watchQuietPeriod;

    /// <summary>Every recording found by the last scan, regardless of the current filter.</summary>
    private List<RecordingViewModel> _allRecordings = [];

    /// <summary>False until the first scan finished, so the empty state doesn't flash at startup.</summary>
    private bool _hasScanned;

    private ReplayFolderWatcher? _watcher;
    private string? _watchedPath;

    /// <summary>The folder changed while a scan was running; scan once more when it's done.</summary>
    private bool _rescanRequested;

    /// <param name="watchQuietPeriod">How long the folder must be quiet before rescanning; tests shorten it.</param>
    public LibraryViewModel(
        AppServices services,
        MediaLoader mediaLoader,
        IDialogService dialogs,
        IUiDispatcher uiDispatcher,
        YouTubeAccountViewModel youTube,
        UploadsViewModel? uploads,
        TimeSpan? watchQuietPeriod = null)
    {
        _services = services;
        _mediaLoader = mediaLoader;
        _dialogs = dialogs;
        _uiDispatcher = uiDispatcher;
        _watchQuietPeriod = watchQuietPeriod;
        YouTube = youTube;
        Uploads = uploads;
        SelectedSort = SortOptions[0];
        LoadViewSettings();
        SelectedRecordings.CollectionChanged += OnSelectionChanged;
        _mediaLoader.ProgressChanged += OnMediaProgressChanged;
        _services.UploadHistory.Changed += OnTagsChanged;
        _services.Tags.Changed += OnTagsChanged;
        RebuildTagSettings();
        YouTube.SignedIn += OnSignedIn;
    }

    /// <summary>Raised when the user wants to watch a recording.</summary>
    public event Action<RecordingViewModel>? PlayRequested;

    /// <summary>Raised when the user wants to upload a recording to YouTube.</summary>
    public event Action<RecordingViewModel>? UploadRequested;

    /// <summary>Raised when the user wants the settings page.</summary>
    public event Action? SettingsRequested;

    /// <summary>The YouTube account area in the sidebar.</summary>
    public YouTubeAccountViewModel YouTube { get; }

    /// <summary>The upload list in the sidebar; null when YouTube isn't set up.</summary>
    public UploadsViewModel? Uploads { get; }

    /// <summary>Update banner and the update section in the sidebar; null hides both.</summary>
    public UpdateViewModel? Updates { get; init; }

    public ObservableCollection<GameGroupViewModel> Games { get; } = [];

    /// <summary>The recordings currently shown, after filtering and sorting.</summary>
    public ObservableCollection<RecordingViewModel> Recordings { get; } = [];

    public ObservableCollection<RecordingViewModel> SelectedRecordings { get; } = [];

    public IReadOnlyList<SortOption> SortOptions { get; } =
    [
        new(LibraryStrings.SortNewest, SortOrder.Newest),
        new(LibraryStrings.SortOldest, SortOrder.Oldest),
        new(LibraryStrings.SortLargest, SortOrder.Largest),
        new(LibraryStrings.SortSmallest, SortOrder.Smallest),
        new(LibraryStrings.SortLongest, SortOrder.Longest),
        new(LibraryStrings.SortShortest, SortOrder.Shortest),
        new(LibraryStrings.SortNameAscending, SortOrder.NameAscending),
        new(LibraryStrings.SortNameDescending, SortOrder.NameDescending),
        new(LibraryStrings.SortGameAscending, SortOrder.GameAscending),
        new(LibraryStrings.SortGameDescending, SortOrder.GameDescending),
    ];

    [ObservableProperty]
    public partial GameGroupViewModel? SelectedGame { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial SortOption SelectedSort { get; set; }

    [ObservableProperty]
    public partial ReplayFolder? Folder { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLibraryEmpty))]
    public partial bool IsScanning { get; set; }

    /// <summary>"Loading thumbnails 42 / 300" while a scan's thumbnails are prepared, otherwise null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoadingMedia))]
    public partial string? LoadingText { get; set; }

    /// <summary>Share of recordings loaded, from 0 to 1.</summary>
    [ObservableProperty]
    public partial double LoadingFraction { get; set; }

    public bool IsLoadingMedia => LoadingText is not null;

    /// <summary>What the action bar says: the selection, or how to get started when nothing is selected.</summary>
    [ObservableProperty]
    public partial string SelectionSummary { get; set; } = s_nothingSelectedHint;

    /// <summary>True while at least one recording is selected; the actions for it only show then.</summary>
    [ObservableProperty]
    public partial bool HasSelection { get; private set; }

    public string FolderSourceText
    {
        get
        {
            if (_services.SessionReplayFolder is not null)
            {
                return LibraryStrings.FolderSessionOnly;
            }

            return Folder?.Source switch
            {
                ReplayFolderSource.NvidiaRegistry => LibraryStrings.FolderFromNvidia,
                ReplayFolderSource.AmdRegistry => LibraryStrings.FolderFromAmd,
                ReplayFolderSource.UserSetting => LibraryStrings.FolderChosen,
                _ => LibraryStrings.FolderDefault,
            };
        }
    }

    /// <summary>The folder was scanned and holds no recordings at all.</summary>
    public bool IsLibraryEmpty => !IsScanning && _hasScanned && _allRecordings.Count == 0;

    /// <summary>There are recordings, but the search or the chosen game hides all of them.</summary>
    public bool HasNoMatches => _allRecordings.Count > 0 && Recordings.Count == 0;

    public string NoMatchesText
    {
        get
        {
            if (SearchText.Trim().Length > 0)
            {
                return Texts.Format(LibraryStrings.NoMatchesSearch, SearchText.Trim());
            }

            if (SelectedTagGroup is { } tag)
            {
                return Texts.Format(LibraryStrings.NoMatchesTag, tag.Name);
            }

            return LibraryStrings.NoMatchesGame;
        }
    }

    /// <summary>
    /// The Refresh button and F5: scans the folder and checks the YouTube channel right away. Automatic rescans
    /// after folder changes use <see cref="RefreshCommand"/>, which checks the channel at most every few minutes.
    /// </summary>
    [RelayCommand]
    private async Task RefreshNowAsync()
    {
        await RefreshCommand.ExecuteAsync(null);
        await CheckChannelAsync(force: true);
    }

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested?.Invoke();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        ReplayFolder folder = ReplayFolderLocator.Resolve(_services.EffectiveReplayFolder);
        Folder = folder;
        OnPropertyChanged(nameof(FolderSourceText));

        WatchFolder(folder.Path);

        IsScanning = true;
        do
        {
            _rescanRequested = false;
            List<Recording> scanned = await Task.Run(() => LibraryScanner.Scan(folder.Path));
            _allRecordings = ReuseUnchanged(scanned);
        }
        while (_rescanRequested);

        ApplyTags();
        _hasScanned = true;
        IsScanning = false;

        RebuildGameGroups();
        RebuildTagGroups();
        RebuildTagSettings();
        ApplyFilter();

        // Only recordings without a thumbnail need loading: new ones, and any a previous run didn't finish.
        // Newest first, which is the default sort order and usually what's on screen.
        List<RecordingViewModel> loadOrder =
        [
            .. _allRecordings
                .Where(item => item.Thumbnail is null)
                .OrderByDescending(item => item.Model.RecordedAt),
        ];
        _mediaLoader.Start(loadOrder);

        // Runs on its own; the library is usable meanwhile and the tags follow when the answer comes.
        _ = CheckChannelAsync(force: false);
    }

    /// <summary>
    /// Keeps the existing item for every file that didn't change, so a rescan keeps its thumbnail,
    /// the selection and the scroll position instead of rebuilding the whole grid.
    /// </summary>
    private List<RecordingViewModel> ReuseUnchanged(List<Recording> scanned)
    {
        // Recording is a record: an unchanged file is scanned into an equal value.
        Dictionary<Recording, RecordingViewModel> existing = [];
        foreach (RecordingViewModel item in _allRecordings)
        {
            existing.TryAdd(item.Model, item);
        }

        List<RecordingViewModel> result = [];
        foreach (Recording recording in scanned)
        {
            RecordingViewModel item = existing.GetValueOrDefault(recording) ?? new RecordingViewModel(recording);
            result.Add(item);
        }

        return result;
    }

    /// <summary>Starts watching <paramref name="path"/>, replacing the watcher of a previous folder.</summary>
    private void WatchFolder(string path)
    {
        if (string.Equals(path, _watchedPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _watcher?.Dispose();
        _watcher = new ReplayFolderWatcher(path, TimeProvider.System, _watchQuietPeriod);
        _watcher.RecordingsChanged += (_, _) => _uiDispatcher.Post(OnRecordingsChanged);
        _watchedPath = path;
    }

    private void OnRecordingsChanged()
    {
        if (RefreshCommand.IsRunning)
        {
            // The running scan may have missed the change; it scans again before finishing.
            _rescanRequested = true;
            return;
        }

        _ = RefreshCommand.ExecuteAsync(null);
    }

    public void Dispose()
    {
        _services.UploadHistory.Changed -= OnTagsChanged;
        _services.Tags.Changed -= OnTagsChanged;
        YouTube.SignedIn -= OnSignedIn;
        _watcher?.Dispose();
        _watcher = null;
    }

    private void OnMediaProgressChanged(int loaded, int total)
    {
        if (loaded >= total)
        {
            LoadingText = null;
            LoadingFraction = 0;
            return;
        }

        LoadingText = Texts.Format(LibraryStrings.LoadingThumbnails, loaded, total);
        LoadingFraction = (double)loaded / total;
    }

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        string? path = await _dialogs.PickFolderAsync(LibraryStrings.ChooseFolderTitle, Folder?.Path);
        if (path is null)
        {
            return;
        }

        // A folder the user picks wins over a --folder session override.
        _services.SessionReplayFolder = null;
        _services.Settings.ReplayFolder = path;
        _services.SaveSettings();
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task UseDetectedFolderAsync()
    {
        _services.SessionReplayFolder = null;
        _services.Settings.ReplayFolder = null;
        _services.SaveSettings();
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(HasSingleSelection))]
    private void Play()
    {
        PlayRequested?.Invoke(SelectedRecordings[0]);
    }

    /// <summary>
    /// The play button on a card: plays that recording, whatever was selected before. It becomes the
    /// only selection, so it is still marked when the user comes back from the player.
    /// </summary>
    [RelayCommand]
    private void PlayRecording(RecordingViewModel item)
    {
        SelectedRecordings.Clear();
        SelectedRecordings.Add(item);
        PlayRequested?.Invoke(item);
    }

    [RelayCommand(CanExecute = nameof(CanUploadToYouTube))]
    private async Task UploadToYouTubeAsync()
    {
        RecordingViewModel item = SelectedRecordings[0];
        if (item.IsOnYouTube && item.Upload is { } upload)
        {
            // Uploading the same file twice is almost always a mistake, and every upload costs API quota.
            bool again = await _dialogs.ConfirmAsync(
                LibraryStrings.AlreadyOnYouTubeTitle,
                Texts.Format(LibraryStrings.AlreadyOnYouTubeMessage, item.FileName, upload.Title),
                LibraryStrings.UploadAgain);
            if (!again)
            {
                return;
            }
        }

        UploadRequested?.Invoke(item);
    }

    [RelayCommand(CanExecute = nameof(IsSelectionOnYouTube))]
    private void OpenOnYouTube()
    {
        _dialogs.OpenInBrowser(SelectedRecordings[0].Upload!.WatchUri);
    }

    /// <summary>
    /// Copies the short link (youtu.be/…) for pasting into Discord and the like. A menu closes without a
    /// trace, so the action bar confirms the copy for a moment. Several copies in a row are fine.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsSelectionOnYouTube), AllowConcurrentExecutions = true)]
    private async Task CopyYouTubeLinkAsync()
    {
        await _dialogs.CopyToClipboardAsync(SelectedRecordings[0].Upload!.WatchUri.AbsoluteUri);
        SelectionSummary = s_linkCopiedNotice;

        await Task.Delay(TimeSpan.FromSeconds(2));
        if (SelectionSummary == s_linkCopiedNotice)
        {
            UpdateSelectionSummary();
        }
    }

    private bool CanUploadToYouTube()
    {
        return YouTube.IsAvailable && HasSingleSelection();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Reveal()
    {
        FileActions.Reveal(SelectedRecordings[0].Model.Path);
    }

    [RelayCommand(CanExecute = nameof(HasSingleSelection))]
    private async Task RenameAsync()
    {
        RecordingViewModel item = SelectedRecordings[0];
        string currentName = Path.GetFileNameWithoutExtension(item.Model.Path);
        string? newName = await _dialogs.PromptAsync(LibraryStrings.RenameTitle, LibraryStrings.RenamePrompt, currentName);
        if (newName is null || newName.Trim() == currentName)
        {
            return;
        }

        string newPath;
        try
        {
            newPath = FileActions.Rename(item.Model.Path, newName);
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowErrorAsync(LibraryStrings.RenameFailed, e.Message);
            return;
        }

        _services.Database.MovePath(item.Model.Path, newPath);
        _services.UploadHistory.MovePath(item.Model.Path, newPath);
        _services.Tags.MovePath(item.Model.Path, newPath);

        // Re-read the file: the new name may mean a different game, date or kind.
        item.Model = LibraryScanner.FromFile(Folder!.Path, new FileInfo(newPath));
        item.Thumbnail = null;
        _ = _mediaLoader.ReloadAsync(item);

        ApplyTags();
        RebuildGameGroups();
        RebuildTagGroups();
        ApplyFilter();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        List<RecordingViewModel> toDelete = [.. SelectedRecordings];
        string message = DeleteQuestion(toDelete);
        bool confirmed = await _dialogs.ConfirmAsync(LibraryStrings.DeleteTitle, message, CommonStrings.Delete, isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        List<string> paths = [.. toDelete.Select(item => item.Model.Path)];
        try
        {
            await Task.Run(() => FileActions.Delete(paths));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            await _dialogs.ShowErrorAsync(LibraryStrings.DeleteFailed, e.Message);
        }

        // Only drop what is really gone; a failed or partial delete keeps the rest.
        List<RecordingViewModel> deleted = [.. toDelete.Where(item => !File.Exists(item.Model.Path))];
        foreach (RecordingViewModel item in deleted)
        {
            _services.Database.Forget(item.Model.Path);
            _services.Tags.Forget(item.Model.Path);
            _allRecordings.Remove(item);
        }

        RebuildGameGroups();
        RebuildTagGroups();
        RebuildTagSettings();
        ApplyFilter();
    }

    private bool HasSingleSelection()
    {
        return SelectedRecordings.Count == 1;
    }

    /// <summary>Names a single recording, counts several; says whether they can come back from the Recycle Bin.</summary>
    private static string DeleteQuestion(List<RecordingViewModel> toDelete)
    {
        string size = Format.Size(toDelete.Sum(item => item.Model.SizeBytes));
        bool toBin = FileActions.HasRecycleBin;
        if (toDelete.Count == 1)
        {
            string text = toBin ? LibraryStrings.DeleteToBinOne : LibraryStrings.DeletePermanentlyOne;
            return Texts.Format(text, toDelete[0].FileName, size);
        }

        string many = toBin ? LibraryStrings.DeleteToBinMany : LibraryStrings.DeletePermanentlyMany;
        return Texts.Format(many, toDelete.Count, size);
    }

    partial void OnSelectedGameChanged(GameGroupViewModel? value)
    {
        ApplyFilter();
    }

    partial void OnSearchTextChanged(string value)
    {
        ApplyFilter();
    }

    partial void OnSelectedSortChanged(SortOption value)
    {
        ApplyFilter();
        NotifySortGlyphsChanged();
    }

    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // First, so the commands below read the new value in their CanExecute.
        HasSelection = SelectedRecordings.Count > 0;
        UpdateSelectionTags();

        PlayCommand.NotifyCanExecuteChanged();
        RevealCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        UploadToYouTubeCommand.NotifyCanExecuteChanged();
        UpdateSelectionSummary();
    }

    private void UpdateSelectionSummary()
    {
        if (!HasSelection)
        {
            SelectionSummary = s_nothingSelectedHint;
            return;
        }

        long totalBytes = SelectedRecordings.Sum(item => item.Model.SizeBytes);
        SelectionSummary = Texts.ForCount(
            SelectedRecordings.Count, LibraryStrings.SelectedOne, LibraryStrings.SelectedMany, Format.Size(totalBytes));
    }

    /// <summary>Rebuilds the sidebar ("All recordings" plus one entry per game, largest first), keeping the selection.</summary>
    private void RebuildGameGroups()
    {
        string? selectedName = SelectedGame?.IsAll == false ? SelectedGame.Name : null;

        Games.Clear();
        long totalBytes = _allRecordings.Sum(item => item.Model.SizeBytes);
        Games.Add(new GameGroupViewModel(LibraryStrings.AllRecordings, _allRecordings.Count, totalBytes, isAll: true));

        IEnumerable<GameGroupViewModel> groups = _allRecordings
            .GroupBy(item => item.Model.Game, StringComparer.OrdinalIgnoreCase)
            .Select(group => new GameGroupViewModel(group.Key, group.Count(), group.Sum(item => item.Model.SizeBytes)))
            // Real games first by size; the catch-all group goes last, wherever its size would put it.
            .OrderBy(group => group.Name == LibraryScanner.UnknownGame)
            .ThenByDescending(group => group.SizeBytes);
        foreach (GameGroupViewModel group in groups)
        {
            Games.Add(group);
        }

        SelectedGame = Games.FirstOrDefault(game => game.Name == selectedName) ?? Games[0];
    }

    private void ApplyFilter()
    {
        IEnumerable<RecordingViewModel> visible = _allRecordings;

        if (SelectedGame is { IsAll: false } game)
        {
            visible = visible.Where(item => string.Equals(item.Model.Game, game.Name, StringComparison.OrdinalIgnoreCase));
        }

        string search = SearchText.Trim();
        if (search.Length > 0)
        {
            visible = visible.Where(item => MatchesSearch(item, search));
        }

        if (SelectedTagGroup is { } tagGroup)
        {
            visible = visible.Where(item => item.HasTag(tagGroup.Tag.Id));
        }

        visible = Sort(visible, SelectedSort.Order);
        SyncRecordings([.. visible]);

        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(NoMatchesText));
    }

    /// <summary>
    /// Changes <see cref="Recordings"/> into <paramref name="target"/> with as few edits as possible.
    /// Clearing and refilling would drop the selection and reset the scroll position on every rescan.
    /// </summary>
    private void SyncRecordings(List<RecordingViewModel> target)
    {
        HashSet<RecordingViewModel> wanted = [.. target];
        for (int index = Recordings.Count - 1; index >= 0; index--)
        {
            if (!wanted.Contains(Recordings[index]))
            {
                Recordings.RemoveAt(index);
            }
        }

        for (int index = 0; index < target.Count; index++)
        {
            RecordingViewModel item = target[index];
            if (index < Recordings.Count && ReferenceEquals(Recordings[index], item))
            {
                continue;
            }

            int currentIndex = Recordings.IndexOf(item);
            if (currentIndex >= 0)
            {
                Recordings.Move(currentIndex, index);
            }
            else
            {
                Recordings.Insert(index, item);
            }
        }
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = "";
        SelectedTagGroup = null;
        SelectedGame = Games.FirstOrDefault();
    }

    private static bool MatchesSearch(RecordingViewModel item, string search)
    {
        return item.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || item.Model.Game.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            || item.FileName.Contains(search, StringComparison.CurrentCultureIgnoreCase);
    }

    private static IEnumerable<RecordingViewModel> Sort(IEnumerable<RecordingViewModel> items, SortOrder order)
    {
        StringComparer byText = StringComparer.CurrentCultureIgnoreCase;
        return order switch
        {
            SortOrder.Oldest => items.OrderBy(item => item.Model.RecordedAt),
            SortOrder.Largest => items.OrderByDescending(item => item.Model.SizeBytes),
            SortOrder.Smallest => items.OrderBy(item => item.Model.SizeBytes),
            SortOrder.Longest => items.OrderByDescending(item => item.Info?.DurationSeconds ?? 0),
            SortOrder.Shortest => items.OrderBy(item => item.Info?.DurationSeconds ?? 0),
            SortOrder.NameAscending => items.OrderBy(item => item.Title, byText),
            SortOrder.NameDescending => items.OrderByDescending(item => item.Title, byText),

            // Within a game, the newest recording comes first.
            SortOrder.GameAscending => items.OrderBy(item => item.Model.Game, byText).ThenByDescending(item => item.Model.RecordedAt),
            SortOrder.GameDescending => items.OrderByDescending(item => item.Model.Game, byText).ThenByDescending(item => item.Model.RecordedAt),
            _ => items.OrderByDescending(item => item.Model.RecordedAt),
        };
    }
}
