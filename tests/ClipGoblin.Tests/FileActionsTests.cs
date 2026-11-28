using ClipGoblin.Core.Platform;

namespace ClipGoblin.Tests;

public sealed class FileActionsTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("clipgoblin-files").FullName;

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void Rename_keeps_extension_and_folder()
    {
        string original = CreateFile("old.mp4");

        string renamed = FileActions.Rename(original, "  Epic clutch  ");

        Assert.Equal(Path.Combine(_directory, "Epic clutch.mp4"), renamed);
        Assert.True(File.Exists(renamed));
        Assert.False(File.Exists(original));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a/b")]
    [InlineData("what?")]
    [InlineData("trailing.")]
    public void Rename_rejects_invalid_names(string name)
    {
        string original = CreateFile("x.mp4");

        Assert.Throws<ArgumentException>(() => FileActions.Rename(original, name));
        Assert.True(File.Exists(original));
    }

    [Fact]
    public void Rename_never_overwrites()
    {
        string original = CreateFile("a.mp4");
        CreateFile("b.mp4");

        Assert.Throws<IOException>(() => FileActions.Rename(original, "b"));
        Assert.True(File.Exists(original));
    }

    /// <summary>On Windows this really fills the user's Recycle Bin, so it only runs when asked for.</summary>
    [Fact]
    public void Delete_removes_files_from_their_folder()
    {
        bool isOptedIn = Environment.GetEnvironmentVariable("CLIPGOBLIN_TEST_RECYCLE") == "1";
        Assert.SkipUnless(!FileActions.HasRecycleBin || isOptedIn, "Set CLIPGOBLIN_TEST_RECYCLE=1 to test the Recycle Bin.");

        string first = CreateFile("a b.mp4");
        string second = CreateFile("c.mp4");

        FileActions.Delete([first, second]);

        Assert.False(File.Exists(first));
        Assert.False(File.Exists(second));
    }

    private string CreateFile(string name)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllText(path, "x");
        return path;
    }
}
