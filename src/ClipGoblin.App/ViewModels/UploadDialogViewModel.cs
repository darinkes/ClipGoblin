using System.Globalization;
using ClipGoblin.App.Resources;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.YouTube;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipGoblin.App.ViewModels;

/// <summary>A visibility choice with a short explanation for gamers who don't know YouTube's terms.</summary>
public sealed record PrivacyOption(VideoPrivacy Privacy, string Name, string Explanation);

/// <summary>
/// The "Upload to YouTube" dialog: title, description, tags and visibility for one video.
/// The dialog only collects the metadata; queueing the upload is up to the caller.
/// </summary>
public sealed partial class UploadDialogViewModel : ObservableObject
{
    public UploadDialogViewModel(Recording recording, VideoPrivacy lastPrivacy, YouTubeAccountViewModel account)
    {
        FilePath = recording.Path;
        Title = SuggestTitle(recording);
        TagsText = recording.Game == LibraryScanner.UnknownGame ? "" : recording.Game;
        SelectedPrivacy = PrivacyOptions.First(option => option.Privacy == lastPrivacy);

        // Uploading needs a signed-in account; the dialog offers signing in instead of failing later.
        Account = account;
        Account.PropertyChanged += (_, _) => ConfirmCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Raised when the user confirms; the metadata is valid at that point.</summary>
    public event Action<VideoMetadata>? Confirmed;

    public YouTubeAccountViewModel Account { get; }

    public string FilePath { get; }

    public string FileName => Path.GetFileName(FilePath);

    public IReadOnlyList<PrivacyOption> PrivacyOptions { get; } =
    [
        new(VideoPrivacy.Unlisted, UploadStrings.Unlisted, UploadStrings.UnlistedHint),
        new(VideoPrivacy.Private, UploadStrings.Private, UploadStrings.PrivateHint),
        new(VideoPrivacy.Public, UploadStrings.Public, UploadStrings.PublicHint),
    ];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationError), nameof(TitleCounter))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Title { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationError))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Description { get; set; } = "";

    /// <summary>Tags as the user types them, separated by commas.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ValidationError))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string TagsText { get; set; }

    [ObservableProperty]
    public partial PrivacyOption SelectedPrivacy { get; set; }

    public string TitleCounter => $"{Title.Length} / {VideoMetadata.MaxTitleLength}";

    /// <summary>Why YouTube would reject the video as filled in, or null if it is fine.</summary>
    public string? ValidationError => CreateMetadata().Validate();

    /// <summary>Builds the metadata from the current input.</summary>
    public VideoMetadata CreateMetadata()
    {
        List<string> tags =
        [
            .. TagsText
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
        return new VideoMetadata(Title.Trim(), Description.Trim(), tags, SelectedPrivacy.Privacy);
    }

    /// <summary>
    /// A title a gamer would plausibly pick: the Highlight's label and the game, or the game and the date.
    /// Files of unknown games keep their file name.
    /// </summary>
    public static string SuggestTitle(Recording recording)
    {
        string title;
        if (recording.Game == LibraryScanner.UnknownGame)
        {
            title = Path.GetFileNameWithoutExtension(recording.Path);
        }
        else if (recording.Kind == RecordingKind.Highlight && recording.Label is not null)
        {
            title = $"{recording.Label} – {recording.Game}";
        }
        else
        {
            string date = recording.RecordedAt.ToString("d", CultureInfo.CurrentCulture);
            title = $"{recording.Game} – {date}";
        }

        return title.Length <= VideoMetadata.MaxTitleLength ? title : title[..VideoMetadata.MaxTitleLength];
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        Confirmed?.Invoke(CreateMetadata());
    }

    private bool CanConfirm()
    {
        return Account.IsSignedIn && ValidationError is null;
    }
}
