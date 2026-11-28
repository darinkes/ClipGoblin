using System.Globalization;
using ClipGoblin.App.ViewModels;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Tests.Fakes;

namespace ClipGoblin.Tests;

public class UploadDialogViewModelTests
{
    private static readonly DateTime s_recordedAt = new(2025, 3, 16, 12, 1, 44, DateTimeKind.Local);

    [Fact]
    public void Highlight_title_uses_its_label_and_the_game()
    {
        // Arrange
        Recording highlight = CreateRecording("Battlefield V", RecordingKind.Highlight, "Kopftreffer-Kill");

        // Act
        string title = UploadDialogViewModel.SuggestTitle(highlight);

        // Assert
        Assert.Equal("Kopftreffer-Kill – Battlefield V", title);
    }

    [Fact]
    public void Replay_and_clip_titles_use_the_game_and_the_date()
    {
        // Arrange
        Recording clip = CreateRecording("Battlefield V", RecordingKind.Clip, "Clip 0m10s-0m20s");
        string date = s_recordedAt.ToString("d", CultureInfo.CurrentCulture);

        // Act
        string title = UploadDialogViewModel.SuggestTitle(clip);

        // Assert
        Assert.Equal($"Battlefield V – {date}", title);
    }

    [Fact]
    public void Recordings_without_a_game_keep_their_file_name()
    {
        // Arrange
        Recording obs = CreateRecording(LibraryScanner.UnknownGame, RecordingKind.Recording, null);

        // Act
        string title = UploadDialogViewModel.SuggestTitle(obs);

        // Assert
        Assert.Equal("recording", title);
    }

    [Fact]
    public void Starts_with_the_game_as_tag_and_the_last_used_privacy()
    {
        // Arrange and act
        var dialog = new UploadDialogViewModel(CreateRecording("Fortnite", RecordingKind.InstantReplay, null), VideoPrivacy.Private, SignedIn());

        // Assert
        Assert.Equal("Fortnite", dialog.TagsText);
        Assert.Equal(VideoPrivacy.Private, dialog.SelectedPrivacy.Privacy);
        Assert.Null(dialog.ValidationError);
    }

    [Fact]
    public void Tags_are_split_trimmed_and_deduplicated()
    {
        // Arrange
        var dialog = new UploadDialogViewModel(CreateRecording("Fortnite", RecordingKind.InstantReplay, null), VideoPrivacy.Unlisted, SignedIn())
        {
            TagsText = "Fortnite,  victory royale , , fortnite,clutch",
        };

        // Act
        VideoMetadata metadata = dialog.CreateMetadata();

        // Assert
        Assert.Equal(["Fortnite", "victory royale", "clutch"], metadata.Tags);
    }

    [Fact]
    public void Invalid_input_blocks_the_upload_and_says_why()
    {
        // Arrange
        var dialog = new UploadDialogViewModel(CreateRecording("Fortnite", RecordingKind.InstantReplay, null), VideoPrivacy.Unlisted, SignedIn());

        // Act
        dialog.Title = "   ";

        // Assert
        Assert.Equal("The title must not be empty.", dialog.ValidationError);
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public void Confirm_hands_over_the_trimmed_metadata()
    {
        // Arrange
        var dialog = new UploadDialogViewModel(CreateRecording("Fortnite", RecordingKind.InstantReplay, null), VideoPrivacy.Unlisted, SignedIn())
        {
            Title = "  Clutch 1v4  ",
            Description = " GG ",
        };
        VideoMetadata? confirmed = null;
        dialog.Confirmed += metadata => confirmed = metadata;

        // Act
        dialog.ConfirmCommand.Execute(null);

        // Assert
        Assert.Equal("Clutch 1v4", confirmed?.Title);
        Assert.Equal("GG", confirmed?.Description);
        Assert.Equal(VideoPrivacy.Unlisted, confirmed?.Privacy);
    }

    [Fact]
    public void Upload_waits_for_sign_in()
    {
        // Arrange
        var account = new FakeYouTubeAccount();
        var dialog = new UploadDialogViewModel(CreateRecording("Fortnite", RecordingKind.InstantReplay, null), VideoPrivacy.Unlisted, new YouTubeAccountViewModel(account, _ => { }));

        // Act and assert
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        Assert.True(dialog.Account.SignInCommand.CanExecute(null));
    }

    private static YouTubeAccountViewModel SignedIn()
    {
        return new YouTubeAccountViewModel(new FakeYouTubeAccount { IsSignedIn = true }, _ => { });
    }

    private static Recording CreateRecording(string game, RecordingKind kind, string? label)
    {
        return new Recording(
            Path: @"C:\Videos\recording.mp4",
            Game: game,
            RecordedAt: s_recordedAt,
            SizeBytes: 1000,
            ModifiedUtc: DateTime.UtcNow,
            Kind: kind,
            Label: label);
    }
}
