using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.YouTube;
using Microsoft.Data.Sqlite;

namespace ClipGoblin.Tests;

public sealed class PersistenceTests : IDisposable
{
    private static readonly MediaInfo s_info = new(30.5, 2560, 1440, 60, "h264", 2);

    private readonly string _directory = Directory.CreateTempSubdirectory("clipgoblin-db").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void Media_info_round_trips_and_survives_reopen()
    {
        string databasePath = Path.Combine(_directory, "a.db");

        using (var database = new LibraryDatabase(databasePath))
        {
            database.SaveMediaInfo(CreateRecording(@"C:\v\a.mp4"), s_info);
        }

        using (var database = new LibraryDatabase(databasePath))
        {
            Assert.Equal(s_info, database.TryGetMediaInfo(CreateRecording(@"C:\v\a.mp4")));
        }
    }

    [Fact]
    public void Database_from_before_the_upload_history_gets_it_and_keeps_its_cache()
    {
        // Arrange: a version 1 database, as written by ClipGoblin before the upload history.
        string databasePath = Path.Combine(_directory, "v1.db");
        using (var database = new LibraryDatabase(databasePath))
        {
            database.SaveMediaInfo(CreateRecording(@"C:\v\a.mp4"), s_info);
        }

        using (var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "DROP TABLE uploads; PRAGMA user_version = 1;";
            command.ExecuteNonQuery();
        }

        // Act
        using var upgraded = new LibraryDatabase(databasePath);
        bool added = upgraded.AddUpload(new UploadRecord(@"C:\v\a.mp4", 100, "abc123", "Clutch ace", DateTimeOffset.UnixEpoch));

        // Assert
        Assert.True(added);
        Assert.Equal("abc123", Assert.Single(upgraded.GetUploads()).VideoId);
        Assert.Equal(s_info, upgraded.TryGetMediaInfo(CreateRecording(@"C:\v\a.mp4")));
    }

    [Fact]
    public void Changed_file_invalidates_cache()
    {
        using var database = new LibraryDatabase(Path.Combine(_directory, "b.db"));
        database.SaveMediaInfo(CreateRecording(@"C:\v\a.mp4"), s_info);

        Assert.Null(database.TryGetMediaInfo(CreateRecording(@"C:\v\a.mp4", sizeBytes: 101)));
        Assert.Null(database.TryGetMediaInfo(CreateRecording(@"C:\v\a.mp4", modifiedTicks: 2000)));
    }

    [Fact]
    public void Move_and_forget()
    {
        using var database = new LibraryDatabase(Path.Combine(_directory, "c.db"));
        database.SaveMediaInfo(CreateRecording(@"C:\v\a.mp4"), s_info);

        database.MovePath(@"C:\v\a.mp4", @"C:\v\b.mp4");
        Assert.Null(database.TryGetMediaInfo(CreateRecording(@"C:\v\a.mp4")));

        // Paths are case-insensitive on Windows.
        Assert.Equal(s_info, database.TryGetMediaInfo(CreateRecording(@"c:\V\B.mp4")));

        database.Forget(@"C:\v\b.mp4");
        Assert.Null(database.TryGetMediaInfo(CreateRecording(@"C:\v\b.mp4")));
    }

    [Fact]
    public void Settings_round_trip_and_tolerate_garbage()
    {
        string settingsPath = Path.Combine(_directory, "settings.json");
        Assert.Null(SettingsStore.Load(settingsPath).ReplayFolder);

        SettingsStore.Save(settingsPath, new AppSettings { ReplayFolder = @"D:\Clips" });
        Assert.Equal(@"D:\Clips", SettingsStore.Load(settingsPath).ReplayFolder);

        File.WriteAllText(settingsPath, "{ not json");
        Assert.Null(SettingsStore.Load(settingsPath).ReplayFolder);
    }

    private static Recording CreateRecording(string path, long sizeBytes = 100, long modifiedTicks = 1000)
    {
        return new Recording(
            Path: path,
            Game: "Game",
            RecordedAt: DateTime.Now,
            SizeBytes: sizeBytes,
            ModifiedUtc: new DateTime(modifiedTicks, DateTimeKind.Utc),
            Kind: RecordingKind.InstantReplay,
            Label: null);
    }
}
