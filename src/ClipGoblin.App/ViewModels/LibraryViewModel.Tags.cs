using System.Collections.ObjectModel;
using ClipGoblin.App.Resources;
using ClipGoblin.Core.Tags;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>
/// The library's tags: on the cards, as a filter in the sidebar, per selection, managed in the settings,
/// and the channel check that keeps "On YouTube" true.
/// </summary>
public sealed partial class LibraryViewModel : ITagEditor
{
    /// <summary>The sidebar shows this many tags until the user asks for all of them.</summary>
    private const int CollapsedTagCount = 6;

    private static readonly TimeSpan s_channelCheckInterval = TimeSpan.FromMinutes(10);

    private DateTimeOffset? _lastChannelCheck;
    private bool _isCheckingChannel;
    private int _tagsInUse;

    /// <summary>True while the sidebar's tag list is refilled, which can clear the list's selection on the way.</summary>
    private bool _isRebuildingTagGroups;

    /// <summary>The tags that occur in the library, with how many recordings have each.</summary>
    public ObservableCollection<TagGroupViewModel> TagGroups { get; } = [];

    public bool HasTagGroups => TagGroups.Count > 0;

    /// <summary>Whether the sidebar lists every tag in use or only the first few.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAllTagsText))]
    public partial bool IsShowingAllTags { get; set; }

    /// <summary>More tags are in use than the sidebar shows when collapsed.</summary>
    public bool HasMoreTags => _tagsInUse > CollapsedTagCount;

    public string ShowAllTagsText => IsShowingAllTags
        ? LibraryStrings.ShowFewerTags
        : Texts.Format(LibraryStrings.ShowAllTags, _tagsInUse);

    /// <summary>The tag filter; null shows recordings with any tags.</summary>
    [ObservableProperty]
    public partial TagGroupViewModel? SelectedTagGroup { get; set; }

    /// <summary>Every tag with a check box for the selected recordings.</summary>
    public ObservableCollection<TagOptionViewModel> SelectionTags { get; } = [];

    /// <summary>The name typed into the tag menu's "New tag" box.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateTagCommand))]
    public partial string NewTagName { get; set; } = "";

    /// <summary>Every tag for the settings, with its colour and how often it is used.</summary>
    public ObservableCollection<TagSettingViewModel> TagSettings { get; } = [];

    /// <summary>Exactly one recording is selected and ClipGoblin uploaded it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenOnYouTubeCommand))]
    [NotifyCanExecuteChangedFor(nameof(CopyYouTubeLinkCommand))]
    public partial bool IsSelectionOnYouTube { get; private set; }

    /// <summary>Reads the channel to keep "On YouTube" up to date; null (tests, no YouTube) leaves the check out.</summary>
    public IChannelReader? ChannelReader { get; init; }

    /// <summary>When the channel was last checked, or why that failed; null before the first check.</summary>
    [ObservableProperty]
    public partial string? ChannelStatusText { get; private set; }

    void ITagEditor.SetColor(Tag tag, TagColor color)
    {
        _services.Tags.SetColor(tag, color);
    }

    bool ITagEditor.Rename(Tag tag, string newName)
    {
        return _services.Tags.RenameTag(tag, newName);
    }

    async Task ITagEditor.DeleteAsync(Tag tag, int recordingCount)
    {
        string usage = recordingCount == 0
            ? LibraryStrings.DeleteTagUsageNone
            : Texts.ForCount(recordingCount, LibraryStrings.DeleteTagUsageOne, LibraryStrings.DeleteTagUsageMany);
        bool confirmed = await _dialogs.ConfirmAsync(
            LibraryStrings.DeleteTagTitle,
            Texts.Format(LibraryStrings.DeleteTagMessage, tag.Name, usage),
            CommonStrings.Delete,
            isDestructive: true);
        if (confirmed)
        {
            _services.Tags.DeleteTag(tag);
        }
    }

    partial void OnSelectedTagGroupChanged(TagGroupViewModel? value)
    {
        ApplyFilter();

        // A tag kept in the list only because it was the filter goes once the filter is cleared. Not right
        // away: the sidebar list is still handling the click that cleared it, and changing its items now made
        // it read past their end and crash.
        if (value is null && !_isRebuildingTagGroups && TagGroups.Any(group => group.Count == 0))
        {
            _uiDispatcher.Post(RebuildTagGroups);
        }
    }

    partial void OnIsShowingAllTagsChanged(bool value)
    {
        RebuildTagGroups();
    }

    /// <summary>
    /// Compares the "On YouTube" tags with the channel: deleted videos lose the tag, videos uploaded another way
    /// get it when YouTube knows their file. Rescans happen often, so they check at most every few minutes;
    /// <paramref name="force"/> checks anyway, e.g. right after signing in or on Refresh.
    /// </summary>
    public async Task CheckChannelAsync(bool force)
    {
        bool canCheck = ChannelReader is not null && YouTube.IsSignedIn && YouTube.CanReadChannel && !_isCheckingChannel;
        DateTimeOffset now = TimeProvider.System.GetUtcNow();
        bool isDue = force || _lastChannelCheck is null || now - _lastChannelCheck >= s_channelCheckInterval;
        if (!canCheck || !isDue)
        {
            return;
        }

        _isCheckingChannel = true;
        _lastChannelCheck = now;
        try
        {
            IReadOnlyList<ChannelVideo> videos = await ChannelReader!.GetVideosAsync(CancellationToken.None);
            _services.UploadHistory.ApplyChannel([.. videos]);
            ChannelStatusText = Texts.Format(LibraryStrings.ChannelChecked, now.ToLocalTime(), videos.Count);
        }
        catch (Exception e) when (e is YouTubeException or HttpRequestException or TaskCanceledException)
        {
            // Offline or quota used up: the tags stay as they are until the next check.
            ChannelStatusText = Texts.Format(LibraryStrings.ChannelCheckFailed, e.Message);
        }
        finally
        {
            _isCheckingChannel = false;
        }
    }

    /// <summary>The "Check now" button in the settings.</summary>
    [RelayCommand]
    private Task CheckChannelNowAsync()
    {
        return CheckChannelAsync(force: true);
    }

    /// <summary>Creates the tag typed into the tag menu and puts it on the selected recordings.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateTag))]
    private void CreateTag()
    {
        Tag tag = _services.Tags.CreateTag(NewTagName);
        NewTagName = "";
        SetTagOnSelection(tag, assigned: true);
    }

    private bool CanCreateTag()
    {
        return NewTagName.Trim().Length > 0;
    }

    private void OnSignedIn()
    {
        _ = CheckChannelAsync(force: true);
    }

    /// <summary>An upload finished or the user changed tags or colours; both may come from a background thread.</summary>
    private void OnTagsChanged(object? sender, EventArgs e)
    {
        _uiDispatcher.Post(() =>
        {
            ApplyTags();
            RebuildTagGroups();
            RebuildTagSettings();
            ApplyFilter();
        });
    }

    /// <summary>Gives every card its tags and its YouTube upload.</summary>
    private void ApplyTags()
    {
        foreach (RecordingViewModel item in _allRecordings)
        {
            item.Upload = _services.UploadHistory.Find(item.Model.Path, item.Model.SizeBytes);
            IReadOnlyList<Tag> tags = _services.Tags.TagsFor(item.Model, item.Upload is not null);
            item.Tags = [.. tags.Select(tag => new TagChip(tag, ToolTipFor(tag, item.Upload)))];
        }

        UpdateSelectionTags();
    }

    private static string? ToolTipFor(Tag tag, UploadRecord? upload)
    {
        bool isUploadTag = tag.Id == BuiltInTags.OnYouTube.Id && upload is not null;
        return isUploadTag ? Texts.Format(LibraryStrings.OnYouTubeAs, upload!.Title) : null;
    }

    /// <summary>
    /// Rebuilds the tag filter in the sidebar, keeping the chosen tag while it still occurs. Collapsed, it shows
    /// the first few tags, plus the chosen one if that is further down.
    /// </summary>
    private void RebuildTagGroups()
    {
        string? selectedId = SelectedTagGroup?.Tag.Id;
        List<TagGroupViewModel> inUse = [];
        foreach (Tag tag in _services.Tags.All)
        {
            // The tag being filtered by stays even when its last recording loses it (e.g. its video was deleted on
            // YouTube): the filter then shows that nothing has it any more, instead of quietly showing everything.
            int count = _allRecordings.Count(item => item.HasTag(tag.Id));
            if (count > 0 || tag.Id == selectedId)
            {
                inUse.Add(new TagGroupViewModel(tag, count));
            }
        }

        _tagsInUse = inUse.Count;
        List<TagGroupViewModel> shown = IsShowingAllTags
            ? inUse
            : [.. inUse.Where((group, index) => index < CollapsedTagCount || group.Tag.Id == selectedId)];

        _isRebuildingTagGroups = true;
        try
        {
            TagGroups.Clear();
            foreach (TagGroupViewModel group in shown)
            {
                TagGroups.Add(group);
            }

            SelectedTagGroup = TagGroups.FirstOrDefault(group => group.Tag.Id == selectedId);
        }
        finally
        {
            _isRebuildingTagGroups = false;
        }

        OnPropertyChanged(nameof(HasTagGroups));
        OnPropertyChanged(nameof(HasMoreTags));
        OnPropertyChanged(nameof(ShowAllTagsText));
    }

    private void RebuildTagSettings()
    {
        TagSettings.Clear();
        foreach (Tag tag in _services.Tags.All)
        {
            int count = _allRecordings.Count(item => item.HasTag(tag.Id));
            TagSettings.Add(new TagSettingViewModel(tag, count, this));
        }
    }

    /// <summary>Refreshes what depends on the selection's tags: the check boxes and "Open on YouTube".</summary>
    private void UpdateSelectionTags()
    {
        IsSelectionOnYouTube = SelectedRecordings is [{ IsOnYouTube: true }];

        SelectionTags.Clear();
        if (SelectedRecordings.Count == 0)
        {
            return;
        }

        foreach (Tag tag in _services.Tags.All)
        {
            int tagged = SelectedRecordings.Count(item => item.HasTag(tag.Id));
            SelectionTags.Add(new TagOptionViewModel(tag, CheckState(tagged, SelectedRecordings.Count), SetTagOnSelection));
        }
    }

    /// <summary>Checked when all have the tag, unchecked when none has it, undecided for a mix.</summary>
    private static bool? CheckState(int tagged, int selected)
    {
        if (tagged == 0)
        {
            return false;
        }

        if (tagged == selected)
        {
            return true;
        }

        return null;
    }

    /// <summary>Adds or removes a tag on every selected recording.</summary>
    private void SetTagOnSelection(Tag tag, bool assigned)
    {
        foreach (RecordingViewModel item in SelectedRecordings.ToList())
        {
            _services.Tags.SetTag(item.Model, item.Upload is not null, tag, assigned);
        }
    }

    [RelayCommand]
    private void ToggleShowAllTags()
    {
        IsShowingAllTags = !IsShowingAllTags;
    }
}
