namespace ClipGoblin.Core.Library;

/// <summary>One video file in the library.</summary>
public sealed record Recording(
    string Path,
    string Game,
    DateTime RecordedAt,
    long SizeBytes,
    DateTime ModifiedUtc,
    RecordingKind Kind,
    string? Label)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>Walks the replay folder and turns video files into <see cref="Recording"/>s.</summary>
public static class LibraryScanner
{
    /// <summary>
    /// Group for files whose game can't be determined, such as OBS recordings.
    /// Shown as is in the sidebar, so it says what is in it rather than "Unsorted".
    /// </summary>
    public const string UnknownGame = "Other recordings";

    public static readonly IReadOnlySet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".flv", ".webm", ".avi", ".m4v",
    };

    /// <summary>Folder ClipGoblin exports clips to, next to the source recording.</summary>
    public const string ClipsFolderName = "Clips";

    /// <summary>
    /// AMD's working folder for the Instant Replay buffer. What is in it is not a finished recording,
    /// so the library and the folder watcher leave it alone.
    /// </summary>
    public const string AmdWorkingFolderName = "replay_cache";

    /// <summary>
    /// Folders that don't name a game. Xbox Game Bar saves to "Captures", ClipGoblin to "Clips";
    /// AMD and the NVIDIA App put their game folders into "Radeon ReLive" and "NVIDIA" below Videos, and
    /// AMD saves desktop recordings into "unknown".
    /// </summary>
    private static readonly HashSet<string> s_genericFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Captures",
        ClipsFolderName,
        "Radeon ReLive",
        "NVIDIA",
        RecordingNameParser.AmdUnknownGame,
    };

    public static List<Recording> Scan(string root, CancellationToken cancellationToken = default)
    {
        var recordings = new List<Recording>();
        if (!Directory.Exists(root))
        {
            return recordings;
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };

        foreach (FileInfo file in new DirectoryInfo(root).EnumerateFiles("*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (VideoExtensions.Contains(file.Extension) && !IsInWorkingFolder(root, file.FullName))
            {
                recordings.Add(FromFile(root, file));
            }
        }

        return recordings;
    }

    public static Recording FromFile(string root, FileInfo file)
    {
        string nameWithoutExtension = Path.GetFileNameWithoutExtension(file.Name);
        ParsedRecordingName parsed = RecordingNameParser.Parse(nameWithoutExtension);
        string game = parsed.Game ?? GameFromFolder(root, file.DirectoryName) ?? UnknownGame;
        RecordingKind kind = IsInClipsFolder(file) ? RecordingKind.Clip : parsed.Kind;

        return new Recording(
            Path: file.FullName,
            Game: game,
            RecordedAt: parsed.RecordedAt ?? file.LastWriteTime,
            SizeBytes: file.Length,
            ModifiedUtc: file.LastWriteTimeUtc,
            Kind: kind,
            Label: parsed.Label);
    }

    /// <summary>
    /// Whether a path below the root is AMD's working folder or lies inside it. Only folders below the
    /// root count, so a replay folder that happens to sit inside such a folder still works.
    /// </summary>
    public static bool IsInWorkingFolder(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal))
        {
            return false;
        }

        string[] parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains(AmdWorkingFolderName, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsInClipsFolder(FileInfo file)
    {
        return string.Equals(file.Directory?.Name, ClipsFolderName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// NVIDIA and AMD save into "&lt;root&gt;\&lt;Game&gt;\", so the first folder below the root that isn't
    /// generic names the game. Skipping generic folders keeps "Videos\Radeon ReLive\&lt;Game&gt;" working
    /// when the root is the Videos folder.
    /// </summary>
    private static string? GameFromFolder(string root, string? directory)
    {
        if (directory is null)
        {
            return null;
        }

        string relative = Path.GetRelativePath(root, directory);
        bool isOutsideRoot = relative == "." || relative.StartsWith("..", StringComparison.Ordinal);
        if (isOutsideRoot)
        {
            return null;
        }

        string[] folders = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        foreach (string folder in folders)
        {
            if (!s_genericFolders.Contains(folder))
            {
                return RecordingNameParser.NormalizeGame(folder);
            }
        }

        return null;
    }
}
