using Avalonia.Media.Imaging;
using ClipGoblin.App.Services;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;

namespace ClipGoblin.App.ViewModels;

/// <summary>One card in the library grid.</summary>
public sealed partial class RecordingViewModel(Recording model) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Details), nameof(FileName))]
    public partial Recording Model { get; set; } = model;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText), nameof(Details))]
    public partial MediaInfo? Info { get; set; }

    [ObservableProperty]
    public partial Bitmap? Thumbnail { get; set; }

    /// <summary>The upload of this file to YouTube, if ClipGoblin uploaded it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOnYouTube), nameof(YouTubeText))]
    public partial UploadRecord? Upload { get; set; }

    public bool IsOnYouTube => Upload is not null;

    public string YouTubeText => Upload is null ? "" : $"On YouTube as \"{Upload.Title}\"";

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

    public string KindText => Model.Kind switch
    {
        RecordingKind.InstantReplay => "Replay",
        RecordingKind.Highlight => "Highlight",
        RecordingKind.Clip => "Clip",
        _ => "",
    };

    public bool HasKind => KindText.Length > 0;

    public bool IsHighlight => Model.Kind == RecordingKind.Highlight;

    public bool IsClip => Model.Kind == RecordingKind.Clip;
}
