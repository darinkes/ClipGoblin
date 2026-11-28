using ClipGoblin.Core.Platform;

namespace ClipGoblin.Tests;

public sealed class FileActionsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clipgoblin-files").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Touch(string name)
    {
        var p = Path.Combine(_dir, name);
        File.WriteAllText(p, "x");
        return p;
    }

    [Fact]
    public void Rename_keeps_extension_and_folder()
    {
        var p = Touch("old.mp4");
        var renamed = FileActions.Rename(p, "  Epic clutch  ");
        Assert.Equal(Path.Combine(_dir, "Epic clutch.mp4"), renamed);
        Assert.True(File.Exists(renamed));
        Assert.False(File.Exists(p));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a/b")]
    [InlineData("what?")]
    [InlineData("trailing.")]
    public void Rename_rejects_invalid_names(string name)
    {
        var p = Touch("x.mp4");
        Assert.Throws<ArgumentException>(() => FileActions.Rename(p, name));
        Assert.True(File.Exists(p));
    }

    [Fact]
    public void Rename_never_overwrites()
    {
        var a = Touch("a.mp4");
        Touch("b.mp4");
        Assert.Throws<IOException>(() => FileActions.Rename(a, "b"));
        Assert.True(File.Exists(a));
    }

    // On Windows this really fills the user's Recycle Bin, so it only runs when asked for.
    [Fact]
    public void Delete_removes_files_from_their_folder()
    {
        Assert.SkipUnless(!FileActions.HasRecycleBin || Environment.GetEnvironmentVariable("CLIPGOBLIN_TEST_RECYCLE") == "1",
            "Set CLIPGOBLIN_TEST_RECYCLE=1 to test the Recycle Bin.");

        var a = Touch("a b.mp4");
        var b = Touch("c.mp4");
        FileActions.Delete([a, b]);
        Assert.False(File.Exists(a));
        Assert.False(File.Exists(b));
    }
}
