using ClipGoblin.Core.YouTube;
using Microsoft.Data.Sqlite;

namespace ClipGoblin.Core.Library;

/// <summary>
/// Local SQLite store: cached probe results and the upload history; tags and favorites will live here later.
/// A cached entry is only valid while the file's size and modification time are unchanged.
/// Thread-safe: all access goes through one connection guarded by a lock.
/// </summary>
public sealed class LibraryDatabase : IDisposable
{
    private const int SchemaVersion = 2;

    private readonly SqliteConnection _connection;
    private readonly Lock _lock = new();

    public LibraryDatabase(string path)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
        };
        _connection = new SqliteConnection(connectionString.ToString());
        _connection.Open();
        Execute("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");
        Migrate();
    }

    public MediaInfo? TryGetMediaInfo(Recording recording)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT duration, width, height, fps, video_codec, audio_tracks
                FROM media_info
                WHERE path = $path AND size = $size AND mtime = $mtime
                """;
            command.Parameters.AddWithValue("$path", NormalizePath(recording.Path));
            command.Parameters.AddWithValue("$size", recording.SizeBytes);
            command.Parameters.AddWithValue("$mtime", recording.ModifiedUtc.Ticks);

            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new MediaInfo(
                DurationSeconds: reader.GetDouble(0),
                Width: reader.GetInt32(1),
                Height: reader.GetInt32(2),
                FramesPerSecond: reader.GetDouble(3),
                VideoCodec: reader.GetString(4),
                AudioTracks: reader.GetInt32(5));
        }
    }

    public void SaveMediaInfo(Recording recording, MediaInfo info)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO media_info (path, size, mtime, duration, width, height, fps, video_codec, audio_tracks)
                VALUES ($path, $size, $mtime, $duration, $width, $height, $fps, $codec, $audio)
                """;
            command.Parameters.AddWithValue("$path", NormalizePath(recording.Path));
            command.Parameters.AddWithValue("$size", recording.SizeBytes);
            command.Parameters.AddWithValue("$mtime", recording.ModifiedUtc.Ticks);
            command.Parameters.AddWithValue("$duration", info.DurationSeconds);
            command.Parameters.AddWithValue("$width", info.Width);
            command.Parameters.AddWithValue("$height", info.Height);
            command.Parameters.AddWithValue("$fps", info.FramesPerSecond);
            command.Parameters.AddWithValue("$codec", info.VideoCodec);
            command.Parameters.AddWithValue("$audio", info.AudioTracks);
            command.ExecuteNonQuery();
        }
    }

    public void MovePath(string oldPath, string newPath)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE OR REPLACE media_info SET path = $new WHERE path = $old";
            command.Parameters.AddWithValue("$old", NormalizePath(oldPath));
            command.Parameters.AddWithValue("$new", NormalizePath(newPath));
            command.ExecuteNonQuery();
        }
    }

    public void Forget(string path)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM media_info WHERE path = $path";
            command.Parameters.AddWithValue("$path", NormalizePath(path));
            command.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        _connection.Dispose();
    }

    /// <summary>Every finished upload in the history, oldest first.</summary>
    public IReadOnlyList<UploadRecord> GetUploads()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT path, size, video_id, title, uploaded_at FROM uploads ORDER BY uploaded_at";

            List<UploadRecord> records = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                records.Add(new UploadRecord(
                    FilePath: reader.GetString(0),
                    SizeBytes: reader.GetInt64(1),
                    VideoId: reader.GetString(2),
                    Title: reader.GetString(3),
                    UploadedAt: new DateTimeOffset(reader.GetInt64(4), TimeSpan.Zero)));
            }

            return records;
        }
    }

    /// <summary>Adds a finished upload; returns false when that video is already in the history.</summary>
    public bool AddUpload(UploadRecord record)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO uploads (video_id, path, size, title, uploaded_at)
                VALUES ($videoId, $path, $size, $title, $uploadedAt)
                """;
            command.Parameters.AddWithValue("$videoId", record.VideoId);
            command.Parameters.AddWithValue("$path", NormalizePath(record.FilePath));
            command.Parameters.AddWithValue("$size", record.SizeBytes);
            command.Parameters.AddWithValue("$title", record.Title);
            command.Parameters.AddWithValue("$uploadedAt", record.UploadedAt.UtcTicks);
            return command.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>Points uploads of a renamed or moved file to its new path.</summary>
    public void MoveUploads(string oldPath, string newPath)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE uploads SET path = $new WHERE path = $old";
            command.Parameters.AddWithValue("$old", NormalizePath(oldPath));
            command.Parameters.AddWithValue("$new", NormalizePath(newPath));
            command.ExecuteNonQuery();
        }
    }

    private void Migrate()
    {
        int version = Convert.ToInt32(Scalar("PRAGMA user_version;"));
        if (version < 1)
        {
            Execute("""
                CREATE TABLE IF NOT EXISTS media_info (
                    path         TEXT PRIMARY KEY,
                    size         INTEGER NOT NULL,
                    mtime        INTEGER NOT NULL,
                    duration     REAL    NOT NULL,
                    width        INTEGER NOT NULL,
                    height       INTEGER NOT NULL,
                    fps          REAL    NOT NULL,
                    video_codec  TEXT    NOT NULL,
                    audio_tracks INTEGER NOT NULL
                );
                """);
        }

        if (version < 2)
        {
            // Which file went to YouTube as which video, kept after the job leaves the upload list.
            Execute("""
                CREATE TABLE IF NOT EXISTS uploads (
                    video_id    TEXT PRIMARY KEY,
                    path        TEXT    NOT NULL,
                    size        INTEGER NOT NULL,
                    title       TEXT    NOT NULL,
                    uploaded_at INTEGER NOT NULL
                );
                CREATE INDEX IF NOT EXISTS uploads_path ON uploads (path);
                """);
        }

        Execute($"PRAGMA user_version = {SchemaVersion};");
    }

    /// <summary>
    /// Windows paths are case-insensitive, so "C:\Videos" and "c:\videos" must map to the same row.
    /// </summary>
    private static string NormalizePath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
    }

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }
}
