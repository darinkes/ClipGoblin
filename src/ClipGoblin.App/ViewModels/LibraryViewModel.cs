using System.Collections.ObjectModel;
using System.Collections.Specialized;
using ClipGoblin.App.Services;
using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

public enum SortOrder
{
    Newest,
    Oldest,
    Largest,
    Longest,
    Name,
}

public sealed record SortOption(string Name, SortOrder Order);

/// <summary>The library page: game sidebar, searchable/sortable recording grid and file actions.</summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private const string NothingSelectedHint = "Double-click a recording to watch it and cut clips.";

    private readonly AppServices _services;
    private readonly MediaLoader _mediaLoader;
    private readonly IDialogService _dialogs;

    /// <summary>Every recording found by the last scan, regardless of the current filter.</summary>
    private List<RecordingViewModel> _allRecordings = [];

    /// <summary>False until the first scan finished, so the empty state doesn't flash at startup.</summary>
    private bool _hasScanned;

    public LibraryViewModel(
        AppServices services,
        MediaLoader mediaLoader,
        IDialogService dialogs,
        YouTubeAccountViewModel youTube,
        UploadsViewModel? uploads)
    {
        _services = services;
        _mediaLoader = mediaLoader;
        _dialogs = dialogs;
        YouTube = youTube;
        Uploads = uploads;
        SelectedSort = SortOptions[0];
        SelectedRecordings.CollectionChanged += OnSelectionChanged;
        _mediaLoader.ProgressChanged += OnMediaProgressChanged;
    }

    /// <summary>Raised when the user wants to watch a recording.</summary>
    public event Action<RecordingViewModel>? PlayRequested;

    /// <summary>Raised when the user wants to upload a recording to YouTube.</summary>
    public event Action<RecordingViewModel>? UploadRequested;

    /// <summary>The YouTube account area in the sidebar.</summary>
    public YouTubeAccountViewModel YouTube { get; }

    /// <summary>The upload list in the sidebar; null when YouTube isn't set up.</summary>
    public UploadsViewModel? Uploads { get; }

    public ObservableCollection<GameGroupViewModel> Games { get; } = [];

    /// <summary>The recordings currently shown, after filtering and sorting.</summary>
    public ObservableCollection<RecordingViewModel> Recordings { get; } = [];

    public ObservableCollection<RecordingViewModel> SelectedRecordings { get; } = [];

    public IReadOnlyList<SortOption> SortOptions { get; } =
    [
        new("Newest first", SortOrder.Newest),
        new("Oldest first", SortOrder.Oldest),
        new("Largest first", SortOrder.Largest),
        new("Longest first", SortOrder.Longest),
        new("Name", SortOrder.Name),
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
    public partial string SelectionSummary { get; set; } = NothingSelectedHint;

    public string FolderSourceText
    {
        get
        {
            if (_services.SessionReplayFolder is not null)
            {
                return "Only for this session (--folder)";
            }

            return Folder?.Source switch
            {
                ReplayFolderSource.NvidiaRegistry => "Detected from the NVIDIA App",
                ReplayFolderSource.UserSetting => "Chosen by you",
                _ => "Default Videos folder",
            };
        }
    }

    /// <summary>The folder was scanned and holds no recordings at all.</summary>
    public bool IsLibraryEmpty => !IsScanning && _hasScanned && _allRecordings.Count == 0;

    /// <summary>There are recordings, but the search or the chosen game hides all of them.</summary>
    public bool HasNoMatches => _allRecordings.Count > 0 && Recordings.Count == 0;

    public string NoMatchesText => SearchText.Trim().Length > 0
        ? $"Nothing matches \"{SearchText.Trim()}\"."
        : "No recordings for this game.";

    [RelayCommand]
    private async Task RefreshAsync()
    {
        ReplayFolder folder = ReplayFolderLocator.Resolve(_services.EffectiveReplayFolder);
        Folder = folder;
        OnPropertyChanged(nameof(FolderSourceText));

        IsScanning = true;
        List<Recording> scanned = await Task.Run(() => LibraryScanner.Scan(folder.Path));
        _allRecordings = [.. scanned.Select(recording => new RecordingViewModel(recording))];
        _hasScanned = true;
        IsScanning = false;

        RebuildGameGroups();
        ApplyFilter();

        // Load newest first, which is the default sort order and usually what's on screen.
        List<RecordingViewModel> loadOrder = [.. _allRecordings.OrderByDescending(item => item.Model.RecordedAt)];
        _mediaLoader.Start(loadOrder);
    }

    private void OnMediaProgressChanged(int loaded, int total)
    {
        if (loaded >= total)
        {
            LoadingText = null;
            LoadingFraction = 0;
            return;
        }

        LoadingText = $"Loading thumbnails {loaded} / {total}";
        LoadingFraction = (double)loaded / total;
    }

    [RelayCommand]
    private async Task ChangeFolderAsync()
    {
        string? path = await _dialogs.PickFolderAsync("Choose the folder with your recordings", Folder?.Path);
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

    [RelayCommand(CanExecute = nameof(CanUploadToYouTube))]
    private void UploadToYouTube()
    {
        UploadRequested?.Invoke(SelectedRecordings[0]);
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
        string? newName = await _dialogs.PromptAsync("Rename recording", "New file name:", currentName);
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
            await _dialogs.ShowErrorAsync("Couldn't rename", e.Message);
            return;
        }

        _services.Database.MovePath(item.Model.Path, newPath);

        // Re-read the file: the new name may mean a different game or date.
        item.Model = LibraryScanner.FromFile(Folder!.Path, new FileInfo(newPath));
        item.Thumbnail = null;
        _ = _mediaLoader.ReloadAsync(item);

        RebuildGameGroups();
        ApplyFilter();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        List<RecordingViewModel> toDelete = [.. SelectedRecordings];
        string what = toDelete.Count == 1 ? $"\"{toDelete[0].FileName}\"" : $"{toDelete.Count} recordings";
        string size = Format.Size(toDelete.Sum(item => item.Model.SizeBytes));
        string message = FileActions.HasRecycleBin
            ? $"Move {what} ({size}) to the Recycle Bin?"
            : $"Permanently delete {what} ({size})? This can't be undone.";

        bool confirmed = await _dialogs.ConfirmAsync("Delete recordings", message, "Delete", isDestructive: true);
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
            await _dialogs.ShowErrorAsync("Couldn't delete", e.Message);
        }

        // Only drop what is really gone; a failed or partial delete keeps the rest.
        List<RecordingViewModel> deleted = [.. toDelete.Where(item => !File.Exists(item.Model.Path))];
        foreach (RecordingViewModel item in deleted)
        {
            _services.Database.Forget(item.Model.Path);
            _allRecordings.Remove(item);
        }

        RebuildGameGroups();
        ApplyFilter();
    }

    private bool HasSelection()
    {
        return SelectedRecordings.Count > 0;
    }

    private bool HasSingleSelection()
    {
        return SelectedRecordings.Count == 1;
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
    }

    private void OnSelectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        PlayCommand.NotifyCanExecuteChanged();
        RevealCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        UploadToYouTubeCommand.NotifyCanExecuteChanged();

        if (SelectedRecordings.Count == 0)
        {
            SelectionSummary = NothingSelectedHint;
            return;
        }

        long totalBytes = SelectedRecordings.Sum(item => item.Model.SizeBytes);
        string count = SelectedRecordings.Count == 1 ? "1 recording" : $"{SelectedRecordings.Count} recordings";
        SelectionSummary = $"{count} selected · {Format.Size(totalBytes)}";
    }

    /// <summary>Rebuilds the sidebar ("All recordings" plus one entry per game, largest first), keeping the selection.</summary>
    private void RebuildGameGroups()
    {
        string? selectedName = SelectedGame?.IsAll == false ? SelectedGame.Name : null;

        Games.Clear();
        long totalBytes = _allRecordings.Sum(item => item.Model.SizeBytes);
        Games.Add(new GameGroupViewModel("All recordings", _allRecordings.Count, totalBytes, isAll: true));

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

        visible = Sort(visible, SelectedSort.Order);

        Recordings.Clear();
        foreach (RecordingViewModel item in visible)
        {
            Recordings.Add(item);
        }

        OnPropertyChanged(nameof(IsLibraryEmpty));
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(NoMatchesText));
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = "";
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
        return order switch
        {
            SortOrder.Oldest => items.OrderBy(item => item.Model.RecordedAt),
            SortOrder.Largest => items.OrderByDescending(item => item.Model.SizeBytes),
            SortOrder.Longest => items.OrderByDescending(item => item.Info?.DurationSeconds ?? 0),
            SortOrder.Name => items.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
            _ => items.OrderByDescending(item => item.Model.RecordedAt),
        };
    }
}
