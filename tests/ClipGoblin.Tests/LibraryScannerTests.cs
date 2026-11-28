using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

public sealed class LibraryScannerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipgoblin-scan").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Touch(string relativePath, int bytes = 10)
    {
        var path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private Recording Single(string fileName) =>
        Assert.Single(LibraryScanner.Scan(_root), r => r.FileName == fileName);

    [Fact]
    public void Finds_videos_recursively_and_skips_other_files()
    {
        Touch("a.mp4");
        Touch(@"Game\b.mkv");
        Touch(@"Game\notes.txt");
        Touch(@"Game\thumb.jpg");

        var names = LibraryScanner.Scan(_root).Select(r => r.FileName).Order();
        Assert.Equal(["a.mp4", "b.mkv"], names);
    }

    [Fact]
    public void Game_from_file_name_wins_over_folder()
    {
        Touch(@"Some Folder\Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4");
        Assert.Equal("Fortnite", Single("Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4").Game);
    }

    [Fact]
    public void Game_falls_back_to_first_folder_below_root()
    {
        Touch(@"Call of Duty  Modern Warfare 2019\sub\clip.mp4");
        Assert.Equal("Call of Duty Modern Warfare 2019", Single("clip.mp4").Game);
    }

    [Fact]
    public void Generic_folders_and_root_files_are_unsorted()
    {
        Touch(@"Captures\clip1.mp4");
        Touch("2020-04-03 15-41-48.mkv");
        Assert.Equal(LibraryScanner.UnsortedGame, Single("clip1.mp4").Game);
        Assert.Equal(LibraryScanner.UnsortedGame, Single("2020-04-03 15-41-48.mkv").Game);
    }

    [Fact]
    public void Date_falls_back_to_file_time()
    {
        var path = Touch("elite.mp4");
        var time = new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Local);
        File.SetLastWriteTime(path, time);
        Assert.Equal(time, Single("elite.mp4").RecordedAt);
    }

    [Fact]
    public void Missing_root_gives_empty_list()
    {
        Assert.Empty(LibraryScanner.Scan(Path.Combine(_root, "nope")));
    }
}
