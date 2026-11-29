using ClipGoblin.Core.Library;

namespace ClipGoblin.Core.YouTube;

/// <summary>A finished upload: which file went to YouTube as which video.</summary>
/// <param name="SizeBytes">The file's size when it was uploaded; a file changed since then is a different video.</param>
public sealed record UploadRecord(string FilePath, long SizeBytes, string VideoId, string Title, DateTimeOffset UploadedAt)
{
    public Uri WatchUri => new UploadedVideo(VideoId).WatchUri;
}

/// <summary>
/// Remembers which files were uploaded to YouTube, so the library can mark them and warn before uploading
/// the same file twice. It fills itself from the upload queue and keeps finished uploads after they are
/// removed from the upload list. It only knows uploads made with ClipGoblin.
/// Thread-safe: the queue reports on a background thread while the UI asks.
/// </summary>
public sealed class UploadHistory
{
    private readonly LibraryDatabase _database;
    private readonly Lock _lock = new();
    private readonly List<UploadRecord> _records;

    /// <param name="queue">Null when YouTube isn't set up; the history then only holds earlier uploads.</param>
    public UploadHistory(LibraryDatabase database, IUploadQueue? queue)
    {
        _database = database;
        _records = [.. database.GetUploads()];
        if (queue is null)
        {
            return;
        }

        // Uploads finished before the history existed are still in the upload list.
        foreach (UploadJob job in queue.Jobs)
        {
            Add(job);
        }

        queue.JobChanged += OnJobChanged;
    }

    /// <summary>Raised on a background thread after an upload finished and was added.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The latest upload of the file at <paramref name="path"/>, or null. A file that was moved or renamed
    /// outside ClipGoblin is still found by its name and size.
    /// </summary>
    public UploadRecord? Find(string path, long sizeBytes)
    {
        string fullPath = Path.GetFullPath(path);
        string fileName = Path.GetFileName(fullPath);
        lock (_lock)
        {
            UploadRecord? samePath = null;
            UploadRecord? sameName = null;
            foreach (UploadRecord record in _records)
            {
                if (record.SizeBytes != sizeBytes)
                {
                    continue;
                }

                if (PathsEqual(record.FilePath, fullPath))
                {
                    samePath = Latest(samePath, record);
                }
                else if (PathsEqual(Path.GetFileName(record.FilePath), fileName))
                {
                    sameName = Latest(sameName, record);
                }
            }

            return samePath ?? sameName;
        }
    }

    /// <summary>Follows a rename or move made in ClipGoblin.</summary>
    public void MovePath(string oldPath, string newPath)
    {
        _database.MoveUploads(oldPath, newPath);
        string oldFullPath = Path.GetFullPath(oldPath);
        string newFullPath = Path.GetFullPath(newPath);
        lock (_lock)
        {
            for (int index = 0; index < _records.Count; index++)
            {
                if (PathsEqual(_records[index].FilePath, oldFullPath))
                {
                    _records[index] = _records[index] with { FilePath = newFullPath };
                }
            }
        }
    }

    /// <summary>Adds an upload once and raises <see cref="Changed"/>; returns false when that video is already known.</summary>
    public bool Remember(UploadRecord record)
    {
        lock (_lock)
        {
            if (_records.Any(existing => existing.VideoId == record.VideoId))
            {
                return false;
            }

            _records.Add(record);
        }

        _database.AddUpload(record);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void OnJobChanged(object? sender, UploadJob job)
    {
        Add(job);
    }

    private void Add(UploadJob job)
    {
        if (job.State != UploadState.Completed || job.VideoId is null)
        {
            return;
        }

        // The size tells a later, changed file with the same name apart. A file that is gone by now
        // can't be shown in the library anyway.
        var file = new FileInfo(job.FilePath);
        if (file.Exists)
        {
            Remember(new UploadRecord(file.FullName, file.Length, job.VideoId, job.Metadata.Title, job.CreatedAt));
        }
    }

    private static UploadRecord Latest(UploadRecord? current, UploadRecord candidate)
    {
        return current is null || candidate.UploadedAt > current.UploadedAt ? candidate : current;
    }

    private static bool PathsEqual(string first, string second)
    {
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(first, second, comparison);
    }
}
