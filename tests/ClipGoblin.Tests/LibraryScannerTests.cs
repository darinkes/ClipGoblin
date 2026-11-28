using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

public sealed class LibraryScannerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("clipgoblin-scan").FullName;

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Finds_videos_recursively_and_skips_other_files()
    {
        CreateFile("a.mp4");
        CreateFile(@"Game\b.mkv");
        CreateFile(@"Game\notes.txt");
        CreateFile(@"Game\thumb.jpg");

        List<string> names = [.. LibraryScanner.Scan(_root).Select(recording => recording.FileName).Order()];

        Assert.Equal(["a.mp4", "b.mkv"], names);
    }

    [Fact]
    public void Game_from_file_name_wins_over_folder()
    {
        CreateFile(@"Some Folder\Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4");

        Assert.Equal("Fortnite", ScanSingle("Fortnite 2023.04.05 - 17.17.39.02.DVR.mp4").Game);
    }

    [Fact]
    public void Game_falls_back_to_first_folder_below_root()
    {
        CreateFile(@"Call of Duty  Modern Warfare 2019\sub\clip.mp4");

        Assert.Equal("Call of Duty Modern Warfare 2019", ScanSingle("clip.mp4").Game);
    }

    [Fact]
    public void Generic_folders_and_root_files_are_unsorted()
    {
        CreateFile(@"Captures\clip1.mp4");
        CreateFile("2020-04-03 15-41-48.mkv");

        Assert.Equal(LibraryScanner.UnsortedGame, ScanSingle("clip1.mp4").Game);
        Assert.Equal(LibraryScanner.UnsortedGame, ScanSingle("2020-04-03 15-41-48.mkv").Game);
    }

    [Fact]
    public void Date_falls_back_to_file_time()
    {
        string path = CreateFile("elite.mp4");
        var fileTime = new DateTime(2021, 5, 6, 7, 8, 9, DateTimeKind.Local);
        File.SetLastWriteTime(path, fileTime);

        Assert.Equal(fileTime, ScanSingle("elite.mp4").RecordedAt);
    }

    [Fact]
    public void Missing_root_gives_empty_list()
    {
        Assert.Empty(LibraryScanner.Scan(Path.Combine(_root, "nope")));
    }

    private string CreateFile(string relativePath)
    {
        string path = Path.Combine(_root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[10]);
        return path;
    }

    private Recording ScanSingle(string fileName)
    {
        return Assert.Single(LibraryScanner.Scan(_root), recording => recording.FileName == fileName);
    }
}
