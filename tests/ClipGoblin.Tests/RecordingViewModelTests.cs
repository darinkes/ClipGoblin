using ClipGoblin.App.ViewModels;
using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

public class RecordingViewModelTests
{
    [Theory]
    [InlineData(RecordingKind.Highlight, "Kopftreffer-Kill", "Battlefield V", "Kopftreffer-Kill")]
    [InlineData(RecordingKind.InstantReplay, null, "Battlefield V", "Battlefield V")]
    [InlineData(RecordingKind.Clip, "Clip 0m04s-0m07s", "Battlefield V", "Battlefield V")]
    [InlineData(RecordingKind.Recording, null, LibraryScanner.UnsortedGame, "2020-04-03 15-41-48")]
    public void Card_title_is_what_a_player_recognises(RecordingKind kind, string? label, string game, string expected)
    {
        // Arrange
        var recording = new Recording(
            Path: @"C:\Videos\2020-04-03 15-41-48.mp4",
            Game: game,
            RecordedAt: DateTime.Now,
            SizeBytes: 1,
            ModifiedUtc: DateTime.UtcNow,
            Kind: kind,
            Label: label);

        // Act
        string title = new RecordingViewModel(recording).Title;

        // Assert
        Assert.Equal(expected, title);
    }
}
