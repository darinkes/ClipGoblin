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

    [Theory]
    [InlineData(@"Radeon ReLive\Some Game\unknown name.mp4")]
    [InlineData(@"NVIDIA\Some Game\unknown name.mp4")]
    [InlineData(@"Radeon ReLive\Some Game\Clips\unknown name.mp4")]
    public void Vendor_folders_are_skipped_to_find_the_game(string relativePath)
    {
        CreateFile(relativePath);

        Assert.Equal("Some Game", ScanSingle("unknown name.mp4").Game);
    }

    [Fact]
    public void Amd_replay_in_videos_folder_gets_its_game()
    {
        CreateFile(@"Radeon ReLive\Path of Exile 2\Path of Exile 2_replay_2026.12.21-00.37.mp4");

        Recording replay = ScanSingle("Path of Exile 2_replay_2026.12.21-00.37.mp4");

        Assert.Equal("Path of Exile 2", replay.Game);
        Assert.Equal(RecordingKind.InstantReplay, replay.Kind);
    }

    [Fact]
    public void Amd_desktop_recording_is_unsorted()
    {
        CreateFile(@"Radeon ReLive\unknown\unknown_2026.12.21-11.36.mp4");

        Recording recording = ScanSingle("unknown_2026.12.21-11.36.mp4");

        Assert.Equal(LibraryScanner.UnknownGame, recording.Game);
        Assert.Equal(RecordingKind.Recording, recording.Kind);
    }

    [Fact]
    public void Amd_working_folder_is_skipped()
    {
        CreateFile(@"replay_cache\buffer.mp4");
        CreateFile(@"Radeon ReLive\Replay_Cache\segment.mp4");
        CreateFile(@"Some Game\kept.mp4");

        List<string> names = [.. LibraryScanner.Scan(_root).Select(recording => recording.FileName)];

        Assert.Equal(["kept.mp4"], names);
    }

    [Fact]
    public void Working_folder_above_the_root_does_not_count()
    {
        string root = Directory.CreateDirectory(Path.Combine(_root, "replay_cache", "library")).FullName;
        File.WriteAllBytes(Path.Combine(root, "clip.mp4"), new byte[10]);

        Assert.Single(LibraryScanner.Scan(root));
    }

    [Fact]
    public void Generic_folders_and_root_files_are_unsorted()
    {
        CreateFile(@"Captures\clip1.mp4");
        CreateFile(@"Radeon ReLive\clip2.mp4");
        CreateFile("2020-04-03 15-41-48.mkv");

        Assert.Equal(LibraryScanner.UnknownGame, ScanSingle("clip1.mp4").Game);
        Assert.Equal(LibraryScanner.UnknownGame, ScanSingle("clip2.mp4").Game);
        Assert.Equal(LibraryScanner.UnknownGame, ScanSingle("2020-04-03 15-41-48.mkv").Game);
    }

    [Fact]
    public void Clips_folder_marks_clips_and_keeps_the_game_of_the_folder_above()
    {
        CreateFile(@"Battlefield V\Clips\my clip.mp4");
        CreateFile(@"Clips\root clip.mp4");
        CreateFile(@"Battlefield V\Battlefield V 2025.03.16 - 12.01.44.05.DVR.mp4");

        Recording clipInGameFolder = ScanSingle("my clip.mp4");
        Recording clipAtRoot = ScanSingle("root clip.mp4");
        Recording replay = ScanSingle("Battlefield V 2025.03.16 - 12.01.44.05.DVR.mp4");

        Assert.Equal(RecordingKind.Clip, clipInGameFolder.Kind);
        Assert.Equal("Battlefield V", clipInGameFolder.Game);
        Assert.Equal(RecordingKind.Clip, clipAtRoot.Kind);
        Assert.Equal(LibraryScanner.UnknownGame, clipAtRoot.Game);
        Assert.Equal(RecordingKind.InstantReplay, replay.Kind);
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
