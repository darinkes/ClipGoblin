using ClipGoblin.Core.YouTube;
using Microsoft.Data.Sqlite;

namespace ClipGoblin.Core.Library;

/// <summary>
/// Local SQLite store: cached probe results, the upload history, user tags and tag changes.
/// A cached entry is only valid while the file's size and modification time are unchanged.
/// Thread-safe: all access goes through one connection guarded by a lock.
/// </summary>
public sealed class LibraryDatabase : IDisposable
{
    private const int SchemaVersion = 6;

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
            command.CommandText = "SELECT path, size, video_id, title, uploaded_at, gone FROM uploads ORDER BY uploaded_at";

            List<UploadRecord> records = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                records.Add(new UploadRecord(
                    FilePath: reader.GetString(0),
                    SizeBytes: reader.GetInt64(1),
                    VideoId: reader.GetString(2),
                    Title: reader.GetString(3),
                    UploadedAt: new DateTimeOffset(reader.GetInt64(4), TimeSpan.Zero),
                    IsGone: reader.GetInt64(5) != 0));
            }

            return records;
        }
    }

    /// <summary>
    /// Adds a finished upload; returns false when that video is already in the history. A bare file name
    /// (from YouTube, which doesn't know the folder) is stored as it is.
    /// </summary>
    public bool AddUpload(UploadRecord record)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO uploads (video_id, path, size, title, uploaded_at, gone, refreshed_at)
                VALUES ($videoId, $path, $size, $title, $uploadedAt, $gone, $uploadedAt)
                """;
            string path = Path.IsPathRooted(record.FilePath) ? NormalizePath(record.FilePath) : record.FilePath;
            command.Parameters.AddWithValue("$videoId", record.VideoId);
            command.Parameters.AddWithValue("$path", path);
            command.Parameters.AddWithValue("$size", record.SizeBytes);
            command.Parameters.AddWithValue("$title", record.Title);
            command.Parameters.AddWithValue("$uploadedAt", record.UploadedAt.UtcTicks);
            command.Parameters.AddWithValue("$gone", record.IsGone ? 1 : 0);
            return command.ExecuteNonQuery() > 0;
        }
    }

    /// <summary>Marks an upload as gone from the channel (deleted on YouTube), or back when it shows up again.</summary>
    public void SetUploadGone(string videoId, bool gone)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE uploads SET gone = $gone WHERE video_id = $videoId";
            command.Parameters.AddWithValue("$videoId", videoId);
            command.Parameters.AddWithValue("$gone", gone ? 1 : 0);
            command.ExecuteNonQuery();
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

    /// <summary>Notes that the channel check has just confirmed every upload in the history.</summary>
    public void MarkUploadsRefreshed(DateTimeOffset refreshedAt)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "UPDATE uploads SET refreshed_at = $refreshedAt";
            command.Parameters.AddWithValue("$refreshedAt", refreshedAt.UtcTicks);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Deletes the uploads YouTube has not confirmed since <paramref name="cutoff"/>.</summary>
    public void DeleteUploadsRefreshedBefore(DateTimeOffset cutoff)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM uploads WHERE refreshed_at < $cutoff";
            command.Parameters.AddWithValue("$cutoff", cutoff.UtcTicks);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Deletes the whole upload history.</summary>
    public void DeleteUploads()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM uploads";
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Tag colours the user changed, by tag ID.</summary>
    public IReadOnlyDictionary<string, string> GetTagColors()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT tag_id, color FROM tag_colors";

            Dictionary<string, string> colors = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                colors[reader.GetString(0)] = reader.GetString(1);
            }

            return colors;
        }
    }

    public void SetTagColor(string tagId, string color)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO tag_colors (tag_id, color) VALUES ($tagId, $color)";
            command.Parameters.AddWithValue("$tagId", tagId);
            command.Parameters.AddWithValue("$color", color);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>The tags the user made: ID, name and colour.</summary>
    public IReadOnlyList<(string Id, string Name, string Color)> GetUserTags()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT id, name, color FROM user_tags";

            List<(string, string, string)> tags = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                tags.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
            }

            return tags;
        }
    }

    /// <summary>Adds a tag of the user's, or saves its new name or colour.</summary>
    public void SaveUserTag(string id, string name, string color)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO user_tags (id, name, color) VALUES ($id, $name, $color)";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$color", color);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Deletes a tag of the user's and takes it off every recording.</summary>
    public void DeleteUserTag(string id)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                DELETE FROM user_tags WHERE id = $id;
                DELETE FROM recording_tags WHERE tag_id = $id;
                """;
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Every per-file tag change: the file's normalized path, the tag and whether it was added or removed.</summary>
    public IReadOnlyList<(string Path, string TagId, bool Assigned)> GetTagChanges()
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT path, tag_id, assigned FROM recording_tags";

            List<(string, string, bool)> changes = [];
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                changes.Add((reader.GetString(0), reader.GetString(1), reader.GetInt64(2) != 0));
            }

            return changes;
        }
    }

    /// <summary>Stores that a tag was added to or removed from a file; null forgets the change.</summary>
    public void SetTagChange(string path, string tagId, bool? assigned)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = assigned is null
                ? "DELETE FROM recording_tags WHERE path = $path AND tag_id = $tagId"
                : "INSERT OR REPLACE INTO recording_tags (path, tag_id, assigned) VALUES ($path, $tagId, $assigned)";
            command.Parameters.AddWithValue("$path", NormalizePath(path));
            command.Parameters.AddWithValue("$tagId", tagId);
            command.Parameters.AddWithValue("$assigned", assigned == true ? 1 : 0);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Moves a file's tag changes along with a rename, or drops them (newPath null) when it was deleted.</summary>
    public void MoveTagChanges(string oldPath, string? newPath)
    {
        lock (_lock)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = newPath is null
                ? "DELETE FROM recording_tags WHERE path = $old"
                : "UPDATE OR REPLACE recording_tags SET path = $new WHERE path = $old";
            command.Parameters.AddWithValue("$old", NormalizePath(oldPath));
            command.Parameters.AddWithValue("$new", newPath is null ? "" : NormalizePath(newPath));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Windows paths are case-insensitive, so "C:\Videos" and "c:\videos" must map to the same row.
    /// Public so caches of these rows can compare paths the same way.
    /// </summary>
    public static string NormalizePath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        return OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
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

        if (version < 3)
        {
            // Tag colours the user changed, and per-file tag changes on top of the automatic tags.
            Execute("""
                CREATE TABLE IF NOT EXISTS tag_colors (
                    tag_id TEXT PRIMARY KEY,
                    color  TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS recording_tags (
                    path     TEXT    NOT NULL,
                    tag_id   TEXT    NOT NULL,
                    assigned INTEGER NOT NULL,
                    PRIMARY KEY (path, tag_id)
                );
                """);
        }

        if (version < 4)
        {
            // Uploads deleted on YouTube stay known, so the upload list can't bring them back at the next start.
            Execute("ALTER TABLE uploads ADD COLUMN gone INTEGER NOT NULL DEFAULT 0;");
        }

        if (version < 5)
        {
            // Tags the user made; their colour lives here too, built-in colours stay in tag_colors.
            Execute("""
                CREATE TABLE IF NOT EXISTS user_tags (
                    id    TEXT PRIMARY KEY,
                    name  TEXT NOT NULL,
                    color TEXT NOT NULL
                );
                """);
        }

        if (version < 6)
        {
            // When YouTube last confirmed an upload; YouTube's API rules allow keeping its data for 30 days
            // without a refresh. Until now, the upload itself was the last confirmation.
            Execute("""
                ALTER TABLE uploads ADD COLUMN refreshed_at INTEGER NOT NULL DEFAULT 0;
                UPDATE uploads SET refreshed_at = uploaded_at;
                """);
        }

        Execute($"PRAGMA user_version = {SchemaVersion};");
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
