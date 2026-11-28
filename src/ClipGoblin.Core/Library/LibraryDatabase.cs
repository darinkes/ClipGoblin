using Microsoft.Data.Sqlite;

namespace ClipGoblin.Core.Library;

/// <summary>
/// Local SQLite store. For now it caches ffprobe results; tags and favorites will live here later.
/// A cached entry is only valid while the file's size and modification time are unchanged.
/// Thread-safe: all access goes through one connection guarded by a lock.
/// </summary>
public sealed class LibraryDatabase : IDisposable
{
    private const int SchemaVersion = 1;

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

    private void Migrate()
    {
        int version = Convert.ToInt32(Scalar("PRAGMA user_version;"));
        if (version >= SchemaVersion)
        {
            return;
        }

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
