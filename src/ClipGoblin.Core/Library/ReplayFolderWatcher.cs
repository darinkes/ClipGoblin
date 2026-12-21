namespace ClipGoblin.Core.Library;

/// <summary>
/// Watches the replay folder and reports when recordings appear, disappear or are renamed, so the
/// library can refresh on its own. A burst of changes (NVIDIA saving a replay, a folder being deleted)
/// becomes one event, and a file that is still being written is only reported once it is closed.
/// Windows sometimes reports a change late (after the quiet period); a recording that is unchanged
/// since it was reported, or a folder whose contents changed, does not make a new event.
/// </summary>
public sealed class ReplayFolderWatcher : IDisposable
{
    /// <summary>What a recording looked like when it was last reported.</summary>
    private readonly record struct FileStamp(long Length, DateTime LastWriteUtc);

    /// <summary>How long the folder must stay quiet before changes are reported.</summary>
    public static readonly TimeSpan DefaultQuietPeriod = TimeSpan.FromSeconds(2);

    private readonly FileSystemWatcher? _watcher;
    private readonly string _root;
    private readonly TimeSpan _quietPeriod;
    private readonly Lock _lock = new();
    private readonly HashSet<string> _pendingVideos = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileStamp> _reportedVideos = new(StringComparer.OrdinalIgnoreCase);
    private readonly ITimer _timer;

    private bool _hasChanges;
    private bool _isDisposed;

    /// <param name="root">The replay folder. If it does not exist, the watcher stays silent.</param>
    public ReplayFolderWatcher(string root, TimeProvider timeProvider, TimeSpan? quietPeriod = null)
    {
        _root = root;
        _quietPeriod = quietPeriod ?? DefaultQuietPeriod;
        _timer = timeProvider.CreateTimer(_ => OnQuiet(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        if (!Directory.Exists(root))
        {
            return;
        }

        _watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,

            // NVIDIA writes large files in many steps; a bigger buffer makes overflows unlikely.
            InternalBufferSize = 64 * 1024,
        };
        _watcher.Created += (_, e) => OnPathCreated(e.FullPath);
        _watcher.Changed += (_, e) => OnVideoChanged(e.FullPath);
        _watcher.Deleted += (_, e) => OnPathRemoved(e.FullPath);
        _watcher.Renamed += (_, e) => OnRenamed(e.OldFullPath, e.FullPath);
        _watcher.Error += (_, _) => OnOverflow();
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>Raised on a background thread once the folder has settled after changes to recordings.</summary>
    public event EventHandler? RecordingsChanged;

    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;
        }

        _watcher?.Dispose();
        _timer.Dispose();
    }

    private void OnPathCreated(string path)
    {
        if (IsIgnored(path))
        {
            return;
        }

        // A new folder may hold recordings that report nothing themselves (a game folder moved in at once).
        if (!IsVideo(path) && Directory.Exists(path))
        {
            MarkChanged();
            return;
        }

        OnVideoChanged(path);
    }

    /// <summary>
    /// Only recordings count here. A folder changes whenever a file in it does, and that file reports
    /// itself, so a changed folder would only repeat (or, reported late, double) an event.
    /// </summary>
    private void OnVideoChanged(string path)
    {
        if (IsIgnored(path) || !IsVideo(path))
        {
            return;
        }

        // Not a change yet: the recording counts once it is no longer being written.
        lock (_lock)
        {
            _pendingVideos.Add(path);
            RestartQuietPeriod();
        }
    }

    private void OnPathRemoved(string path)
    {
        if (IsIgnored(path))
        {
            return;
        }

        // A deleted folder only reports itself, not the recordings inside, so any removal counts.
        lock (_lock)
        {
            _pendingVideos.Remove(path);
            ForgetReported(path);
        }

        MarkChanged();
    }

    private void OnRenamed(string oldPath, string newPath)
    {
        // NVIDIA and ClipGoblin's exporter write under a temporary name and rename at the end.
        lock (_lock)
        {
            _pendingVideos.Remove(oldPath);
            ForgetReported(oldPath);
        }

        if (IsVideo(newPath))
        {
            // The new name may still be open for writing; it counts once it is closed.
            OnVideoChanged(newPath);
        }

        // Leaving AMD's working folder is a new recording (handled above), not a lost one.
        bool recordingLeft = IsVideo(oldPath) && !IsIgnored(oldPath);
        bool folderRenamed = Directory.Exists(newPath) && !IsIgnored(newPath);
        if (recordingLeft || folderRenamed)
        {
            // A recording left under its old name, or a folder of recordings was renamed.
            MarkChanged();
        }
    }

    /// <summary>Too many changes at once: Windows dropped some, so the library must look again anyway.</summary>
    private void OnOverflow()
    {
        MarkChanged();
    }

    private void MarkChanged()
    {
        lock (_lock)
        {
            _hasChanges = true;
            RestartQuietPeriod();
        }
    }

    /// <summary>Callers hold the lock.</summary>
    private void RestartQuietPeriod()
    {
        if (!_isDisposed)
        {
            _timer.Change(_quietPeriod, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnQuiet()
    {
        lock (_lock)
        {
            if (_isDisposed)
            {
                return;
            }

            // Finished recordings become changes; ones still open for writing are checked again later,
            // without holding back other changes (a manual recording can run for an hour).
            foreach (string path in _pendingVideos.ToList())
            {
                if (IsStillBeingWritten(path))
                {
                    continue;
                }

                _pendingVideos.Remove(path);
                _hasChanges |= IsNewSinceReported(path);
            }

            if (_pendingVideos.Count > 0)
            {
                RestartQuietPeriod();
            }

            if (!_hasChanges)
            {
                return;
            }

            _hasChanges = false;
        }

        RecordingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Whether a finished recording differs from when it was last reported, and remembers it as reported.
    /// The quiet period may find a recording closed before Windows reports the close; that late report
    /// then finds the same size and write time and is not a change. Callers hold the lock.
    /// </summary>
    private bool IsNewSinceReported(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            // Gone again before it settled; that is still a change to the folder.
            _reportedVideos.Remove(path);
            return true;
        }

        var stamp = new FileStamp(file.Length, file.LastWriteTimeUtc);
        if (_reportedVideos.TryGetValue(path, out FileStamp reported) && reported == stamp)
        {
            return false;
        }

        _reportedVideos[path] = stamp;
        return true;
    }

    /// <summary>Forgets a removed recording, or every recording in a removed folder. Callers hold the lock.</summary>
    private void ForgetReported(string path)
    {
        string folderPrefix = Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar;
        List<string> forgotten = [.. _reportedVideos.Keys.Where(reported =>
            string.Equals(reported, path, StringComparison.OrdinalIgnoreCase)
            || reported.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))];
        foreach (string reported in forgotten)
        {
            _reportedVideos.Remove(reported);
        }
    }

    /// <summary>
    /// NVIDIA keeps a recording open for writing until it is complete. Opening it while denying other
    /// writers then fails with a sharing violation. Any other outcome (opened, gone, no access) means
    /// nobody is writing it.
    /// </summary>
    private static bool IsStillBeingWritten(string path)
    {
        const int SharingViolation = unchecked((int)0x80070020);
        const int LockViolation = unchecked((int)0x80070021);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (IOException exception) when (exception.HResult is SharingViolation or LockViolation)
        {
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>AMD keeps its replay buffer in a working folder that changes all the time.</summary>
    private bool IsIgnored(string path)
    {
        return LibraryScanner.IsInWorkingFolder(_root, path);
    }

    private static bool IsVideo(string path)
    {
        return LibraryScanner.VideoExtensions.Contains(Path.GetExtension(path));
    }
}
