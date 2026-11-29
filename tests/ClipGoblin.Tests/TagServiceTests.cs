using ClipGoblin.Core.Library;
using ClipGoblin.Core.Tags;
using Microsoft.Data.Sqlite;

namespace ClipGoblin.Tests;

public sealed class TagServiceTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("clipgoblin-tags").FullName;
    private readonly List<LibraryDatabase> _databases = [];

    public void Dispose()
    {
        foreach (LibraryDatabase database in _databases)
        {
            database.Dispose();
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    [Theory]
    [InlineData(RecordingKind.InstantReplay, false, "Replay")]
    [InlineData(RecordingKind.Highlight, false, "Highlight")]
    [InlineData(RecordingKind.Clip, true, "Clip,On YouTube")]
    [InlineData(RecordingKind.Recording, false, "")]
    public void Recordings_get_their_built_in_tags_automatically(RecordingKind kind, bool isOnYouTube, string expected)
    {
        // Arrange
        TagService tags = CreateService();

        // Act
        IReadOnlyList<Tag> found = tags.TagsFor(CreateRecording(@"C:\v\a.mp4", kind), isOnYouTube);

        // Assert
        Assert.Equal(expected, string.Join(",", found.Select(tag => tag.Name)));
    }

    [Fact]
    public void User_can_remove_an_automatic_tag_and_add_another_and_it_is_saved()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        TagService tags = CreateService(databasePath);
        Recording replay = CreateRecording(@"C:\v\a.mp4", RecordingKind.InstantReplay);
        int changes = 0;
        tags.Changed += (_, _) => changes++;

        // Act
        tags.SetTag(replay, isOnYouTube: false, BuiltInTags.Replay, assigned: false);
        tags.SetTag(replay, isOnYouTube: false, BuiltInTags.OnYouTube, assigned: true);
        TagService reopened = CreateService(databasePath);

        // Assert
        Assert.Equal(["On YouTube"], tags.TagsFor(replay, isOnYouTube: false).Select(tag => tag.Name));
        Assert.Equal(["On YouTube"], reopened.TagsFor(replay, isOnYouTube: false).Select(tag => tag.Name));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Undoing_a_change_follows_the_automatic_tag_again()
    {
        // Arrange
        TagService tags = CreateService();
        Recording recording = CreateRecording(@"C:\v\a.mp4", RecordingKind.Recording);
        tags.SetTag(recording, isOnYouTube: false, BuiltInTags.OnYouTube, assigned: false);

        // Act: the user's "not on YouTube" matched the automatic state, so a later upload shows up.
        IReadOnlyList<Tag> afterUpload = tags.TagsFor(recording, isOnYouTube: true);

        // Assert
        Assert.Equal(["On YouTube"], afterUpload.Select(tag => tag.Name));
    }

    [Fact]
    public void Built_in_tags_can_be_recoloured_and_keep_their_colour()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        TagService tags = CreateService(databasePath);

        // Act
        tags.SetColor(BuiltInTags.Highlight, TagColor.Purple);
        TagService reopened = CreateService(databasePath);
        Recording highlight = CreateRecording(@"C:\v\a.mp4", RecordingKind.Highlight);

        // Assert
        Assert.Equal(TagColor.Purple, reopened.All.Single(tag => tag.Id == BuiltInTags.Highlight.Id).Color);
        Assert.Equal(TagColor.Purple, reopened.TagsFor(highlight, isOnYouTube: false).Single().Color);
        Assert.Equal(BuiltInTags.All.Count, reopened.All.Count);
    }

    [Fact]
    public void Tag_changes_follow_a_rename_and_go_with_a_delete()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        TagService tags = CreateService(databasePath);
        Recording original = CreateRecording(@"C:\v\a.mp4", RecordingKind.Recording);
        Recording renamed = CreateRecording(@"C:\v\Clutch ace.mp4", RecordingKind.Recording);
        tags.SetTag(original, isOnYouTube: false, BuiltInTags.Highlight, assigned: true);

        // Act
        tags.MovePath(original.Path, renamed.Path);
        bool keptAfterRename = CreateService(databasePath).TagsFor(renamed, isOnYouTube: false).Any();
        tags.Forget(renamed.Path);

        // Assert
        Assert.True(keptAfterRename);
        Assert.Empty(CreateService(databasePath).TagsFor(renamed, isOnYouTube: false));
    }

    [Fact]
    public void User_tag_can_be_made_put_on_a_recording_and_kept()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        TagService tags = CreateService(databasePath);
        Recording recording = CreateRecording(@"C:\v\a.mp4", RecordingKind.InstantReplay);

        // Act
        Tag funny = tags.CreateTag("  Funny  ");
        tags.SetTag(recording, isOnYouTube: false, funny, assigned: true);
        TagService reopened = CreateService(databasePath);

        // Assert
        Assert.Equal("Funny", funny.Name);
        Assert.False(funny.IsBuiltIn);
        Assert.Equal(["Replay", "Funny"], reopened.TagsFor(recording, isOnYouTube: false).Select(tag => tag.Name));
        Assert.Equal(BuiltInTags.All.Count + 1, reopened.All.Count);
    }

    [Fact]
    public void Same_name_twice_gives_the_existing_tag()
    {
        // Arrange
        TagService tags = CreateService();
        Tag first = tags.CreateTag("Funny");

        // Act
        Tag again = tags.CreateTag("funny");
        Tag builtIn = tags.CreateTag("highlight");

        // Assert
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(BuiltInTags.Highlight.Id, builtIn.Id);
        Assert.Equal(BuiltInTags.All.Count + 1, tags.All.Count);
    }

    [Fact]
    public void User_tags_can_be_renamed_and_deleted_but_built_in_ones_not()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        TagService tags = CreateService(databasePath);
        Recording recording = CreateRecording(@"C:\v\a.mp4", RecordingKind.Recording);
        Tag funny = tags.CreateTag("Funny");
        Tag fail = tags.CreateTag("Fail");
        tags.SetTag(recording, isOnYouTube: false, fail, assigned: true);

        // Act
        bool renamed = tags.RenameTag(funny, "Clutch");
        bool renamedToTaken = tags.RenameTag(funny, "Fail");
        bool renamedBuiltIn = tags.RenameTag(BuiltInTags.Replay, "Replays");
        bool deleted = tags.DeleteTag(fail);
        bool deletedBuiltIn = tags.DeleteTag(BuiltInTags.Replay);
        TagService reopened = CreateService(databasePath);

        // Assert
        Assert.True(renamed);
        Assert.False(renamedToTaken);
        Assert.False(renamedBuiltIn);
        Assert.True(deleted);
        Assert.False(deletedBuiltIn);
        Assert.Equal(["Replay", "Highlight", "Clip", "On YouTube", "Clutch"], reopened.All.Select(tag => tag.Name));
        Assert.Empty(reopened.TagsFor(recording, isOnYouTube: false));
    }

    [Fact]
    public void New_tags_get_different_colours_and_can_be_recoloured()
    {
        // Arrange
        string databasePath = Path.Combine(_directory, "library.db");
        TagService tags = CreateService(databasePath);

        // Act
        Tag first = tags.CreateTag("One");
        Tag second = tags.CreateTag("Two");
        tags.SetColor(second, TagColor.Red);
        TagService reopened = CreateService(databasePath);

        // Assert
        Assert.NotEqual(first.Color, second.Color);
        Assert.Equal(TagColor.Red, reopened.All.Single(tag => tag.Id == second.Id).Color);
    }

    private TagService CreateService(string? databasePath = null)
    {
        var database = new LibraryDatabase(databasePath ?? Path.Combine(_directory, "library.db"));
        _databases.Add(database);
        return new TagService(database);
    }

    private static Recording CreateRecording(string path, RecordingKind kind)
    {
        return new Recording(
            Path: path,
            Game: "Game",
            RecordedAt: DateTime.Now,
            SizeBytes: 100,
            ModifiedUtc: DateTime.UtcNow,
            Kind: kind,
            Label: null);
    }
}
