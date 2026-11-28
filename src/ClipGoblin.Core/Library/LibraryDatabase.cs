using Microsoft.Data.Sqlite;

namespace ClipGoblin.Core.Library;

/// <summary>
/// Local SQLite store. For now it caches ffprobe results; tags and favorites will live here later.
/// An entry is only valid while the file's size and modification time are unchanged.
/// Thread-safe: all access goes through one connection guarded by a lock.
/// </summary>
public sealed class LibraryDatabase : IDisposable
{
    private const int SchemaVersion = 1;

    private readonly SqliteConnection _db;
    private readonly Lock _lock = new();

    public LibraryDatabase(string path)
    {
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        _db.Open();
        Execute("PRAGMA journal_mode = WAL; PRAGMA synchronous = NORMAL;");
        Migrate();
    }

    private void Migrate()
    {
        var version = Convert.ToInt32(Scalar("PRAGMA user_version;"));
        if (version >= SchemaVersion) return;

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

    public MediaInfo? TryGetMediaInfo(Recording r)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT duration, width, height, fps, video_codec, audio_tracks
                FROM media_info WHERE path = $path AND size = $size AND mtime = $mtime
                """;
            cmd.Parameters.AddWithValue("$path", Key(r.Path));
            cmd.Parameters.AddWithValue("$size", r.SizeBytes);
            cmd.Parameters.AddWithValue("$mtime", r.ModifiedUtc.Ticks);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            return new MediaInfo(reader.GetDouble(0), reader.GetInt32(1), reader.GetInt32(2),
                reader.GetDouble(3), reader.GetString(4), reader.GetInt32(5));
        }
    }

    public void SaveMediaInfo(Recording r, MediaInfo info)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT OR REPLACE INTO media_info (path, size, mtime, duration, width, height, fps, video_codec, audio_tracks)
                VALUES ($path, $size, $mtime, $duration, $width, $height, $fps, $codec, $audio)
                """;
            cmd.Parameters.AddWithValue("$path", Key(r.Path));
            cmd.Parameters.AddWithValue("$size", r.SizeBytes);
            cmd.Parameters.AddWithValue("$mtime", r.ModifiedUtc.Ticks);
            cmd.Parameters.AddWithValue("$duration", info.DurationSeconds);
            cmd.Parameters.AddWithValue("$width", info.Width);
            cmd.Parameters.AddWithValue("$height", info.Height);
            cmd.Parameters.AddWithValue("$fps", info.FramesPerSecond);
            cmd.Parameters.AddWithValue("$codec", info.VideoCodec);
            cmd.Parameters.AddWithValue("$audio", info.AudioTracks);
            cmd.ExecuteNonQuery();
        }
    }

    public void MovePath(string oldPath, string newPath)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "UPDATE OR REPLACE media_info SET path = $new WHERE path = $old";
            cmd.Parameters.AddWithValue("$old", Key(oldPath));
            cmd.Parameters.AddWithValue("$new", Key(newPath));
            cmd.ExecuteNonQuery();
        }
    }

    public void Forget(string path)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "DELETE FROM media_info WHERE path = $path";
            cmd.Parameters.AddWithValue("$path", Key(path));
            cmd.ExecuteNonQuery();
        }
    }

    // Windows paths are case-insensitive: normalise so "C:\Videos" and "c:\videos" hit the same row.
    private static string Key(string path)
    {
        var full = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? full.ToUpperInvariant() : full;
    }

    private void Execute(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private object? Scalar(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public void Dispose() => _db.Dispose();
}
