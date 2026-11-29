using System.Collections.ObjectModel;
using ClipGoblin.Core.Tags;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>The library's tags: on the cards, as a filter in the sidebar, per selection and in the settings.</summary>
public sealed partial class LibraryViewModel
{
    private static readonly TimeSpan s_channelCheckInterval = TimeSpan.FromMinutes(10);

    private DateTimeOffset? _lastChannelCheck;
    private bool _isCheckingChannel;

    /// <summary>The tags that occur in the library, with how many recordings have each.</summary>
    public ObservableCollection<TagGroupViewModel> TagGroups { get; } = [];

    public bool HasTagGroups => TagGroups.Count > 0;

    /// <summary>The tag filter; null shows recordings with any tags.</summary>
    [ObservableProperty]
    public partial TagGroupViewModel? SelectedTagGroup { get; set; }

    /// <summary>Every tag with a check box for the selected recordings.</summary>
    public ObservableCollection<TagOptionViewModel> SelectionTags { get; } = [];

    /// <summary>Every tag with its colour, for the settings.</summary>
    public ObservableCollection<TagColorViewModel> TagColors { get; } = [];

    /// <summary>Exactly one recording is selected and ClipGoblin uploaded it.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenOnYouTubeCommand))]
    public partial bool IsSelectionOnYouTube { get; private set; }

    /// <summary>Reads the channel to keep "On YouTube" up to date; null (tests, no YouTube) leaves the check out.</summary>
    public IChannelReader? ChannelReader { get; init; }

    /// <summary>When the channel was last checked, or why that failed; null before the first check.</summary>
    [ObservableProperty]
    public partial string? ChannelStatusText { get; private set; }

    partial void OnSelectedTagGroupChanged(TagGroupViewModel? value)
    {
        ApplyFilter();
    }

    /// <summary>
    /// Compares the "On YouTube" tags with the channel: deleted videos lose the tag, videos uploaded another way
    /// get it when YouTube knows their file. Rescans happen often, so they check at most every few minutes;
    /// <paramref name="force"/> checks anyway, e.g. right after signing in.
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
            ChannelStatusText = $"Channel checked at {now.ToLocalTime():t}: {videos.Count} videos.";
        }
        catch (Exception e) when (e is YouTubeException or HttpRequestException or TaskCanceledException)
        {
            // Offline or quota used up: the tags stay as they are until the next check.
            ChannelStatusText = $"Couldn't check the channel: {e.Message}";
        }
        finally
        {
            _isCheckingChannel = false;
        }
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
            RebuildTagColors();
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
        return isUploadTag ? $"On YouTube as \"{upload!.Title}\"" : null;
    }

    /// <summary>Rebuilds the tag filter in the sidebar, keeping the chosen tag while it still occurs.</summary>
    private void RebuildTagGroups()
    {
        string? selectedId = SelectedTagGroup?.Tag.Id;
        TagGroups.Clear();
        foreach (Tag tag in _services.Tags.All)
        {
            int count = _allRecordings.Count(item => item.HasTag(tag.Id));
            if (count > 0)
            {
                TagGroups.Add(new TagGroupViewModel(tag, count));
            }
        }

        SelectedTagGroup = TagGroups.FirstOrDefault(group => group.Tag.Id == selectedId);
        OnPropertyChanged(nameof(HasTagGroups));
    }

    private void RebuildTagColors()
    {
        TagColors.Clear();
        foreach (Tag tag in _services.Tags.All)
        {
            TagColors.Add(new TagColorViewModel(tag, _services.Tags.SetColor));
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
}
