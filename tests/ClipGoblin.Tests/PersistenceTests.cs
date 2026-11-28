using ClipGoblin.Core;
using ClipGoblin.Core.Library;

namespace ClipGoblin.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("clipgoblin-db").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static Recording Rec(string path, long size = 100, long ticks = 1000) =>
        new(path, "Game", DateTime.Now, size, new DateTime(ticks, DateTimeKind.Utc), RecordingKind.InstantReplay, null);

    private static readonly MediaInfo Info = new(30.5, 2560, 1440, 60, "h264", 2);

    [Fact]
    public void Media_info_round_trips_and_survives_reopen()
    {
        var db = Path.Combine(_dir, "a.db");
        using (var d = new LibraryDatabase(db)) d.SaveMediaInfo(Rec(@"C:\v\a.mp4"), Info);
        using (var d = new LibraryDatabase(db)) Assert.Equal(Info, d.TryGetMediaInfo(Rec(@"C:\v\a.mp4")));
    }

    [Fact]
    public void Changed_file_invalidates_cache()
    {
        using var d = new LibraryDatabase(Path.Combine(_dir, "b.db"));
        d.SaveMediaInfo(Rec(@"C:\v\a.mp4"), Info);
        Assert.Null(d.TryGetMediaInfo(Rec(@"C:\v\a.mp4", size: 101)));
        Assert.Null(d.TryGetMediaInfo(Rec(@"C:\v\a.mp4", ticks: 2000)));
    }

    [Fact]
    public void Move_and_forget()
    {
        using var d = new LibraryDatabase(Path.Combine(_dir, "c.db"));
        d.SaveMediaInfo(Rec(@"C:\v\a.mp4"), Info);
        d.MovePath(@"C:\v\a.mp4", @"C:\v\b.mp4");
        Assert.Null(d.TryGetMediaInfo(Rec(@"C:\v\a.mp4")));
        Assert.Equal(Info, d.TryGetMediaInfo(Rec(@"c:\V\B.mp4")));   // case-insensitive on Windows
        d.Forget(@"C:\v\b.mp4");
        Assert.Null(d.TryGetMediaInfo(Rec(@"C:\v\b.mp4")));
    }

    [Fact]
    public void Settings_round_trip_and_tolerate_garbage()
    {
        var path = Path.Combine(_dir, "settings.json");
        Assert.Null(SettingsStore.Load(path).ReplayFolder);

        SettingsStore.Save(path, new AppSettings { ReplayFolder = @"D:\Clips" });
        Assert.Equal(@"D:\Clips", SettingsStore.Load(path).ReplayFolder);

        File.WriteAllText(path, "{ not json");
        Assert.Null(SettingsStore.Load(path).ReplayFolder);
    }
}
