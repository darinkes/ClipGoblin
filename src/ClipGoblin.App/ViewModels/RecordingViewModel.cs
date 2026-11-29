using Avalonia.Media.Imaging;
using ClipGoblin.App.Services;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.Tags;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>One recording in the library, shown as a card or as a row of the details list.</summary>
public sealed partial class RecordingViewModel(Recording model) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Details), nameof(FileName), nameof(Game), nameof(DateText), nameof(SizeText))]
    public partial Recording Model { get; set; } = model;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText), nameof(Details), nameof(ResolutionText))]
    public partial MediaInfo? Info { get; set; }

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    /// <summary>The upload of this file to YouTube, if ClipGoblin uploaded it; "Open on YouTube" needs it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnYouTube))]
    public partial UploadRecord? Upload { get; set; }

    /// <summary>
    /// ClipGoblin uploaded it and the user hasn't removed the "On YouTube" tag. Removing the tag is how the user
    /// says the video is gone (deleted on YouTube, for example), so the old link and the duplicate warning go too.
    /// </summary>
    public bool IsOnYouTube => Upload is not null && HasTag(BuiltInTags.OnYouTube.Id);

    /// <summary>The tags shown on the card, automatic and user-made, in display order.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnYouTube), nameof(HasTags))]
    public partial IReadOnlyList<TagChip> Tags { get; set; } = [];

    /// <summary>The details list only makes room for the tag line when there is something to show.</summary>
    public bool HasTags => Tags.Count > 0;

    public bool HasTag(string tagId)
    {
        return Tags.Any(chip => chip.Tag.Id == tagId);
    }

    public string FileName => Model.FileName;

    /// <summary>The Highlight label, else the game, else (for unsorted files) the file name.</summary>
    public string Title
    {
        get
        {
            // A clip's label is technical ("Clip 0m04s-0m07s"); its badge and duration already say what it is.
            bool hasUsefulLabel = Model.Label is not null && Model.Kind != RecordingKind.Clip;
            if (hasUsefulLabel)
            {
                return Model.Label!;
            }

            if (Model.Game == LibraryScanner.UnknownGame)
            {
                return Path.GetFileNameWithoutExtension(Model.Path);
            }

            return Model.Game;
        }
    }

    /// <summary>Second line on the card: date, size and (once known) resolution.</summary>
    public string Details
    {
        get
        {
            var parts = new List<string> { Format.Date(Model.RecordedAt), Format.Size(Model.SizeBytes) };
            if (Info is { Height: > 0 })
            {
                parts.Add(Info.Resolution);
            }

            return string.Join(" · ", parts);
        }
    }

    public string DurationText => Info is null ? "" : Format.Duration(Info.DurationSeconds);

    // Columns of the details list.
    public string Game => Model.Game;

    public string DateText => Format.Date(Model.RecordedAt);

    public string SizeText => Format.Size(Model.SizeBytes);

    /// <summary>"1080p" once the file was probed; empty until then rather than a question mark.</summary>
    public string ResolutionText => Info is { Height: > 0 } ? Info.Resolution : "";
}
