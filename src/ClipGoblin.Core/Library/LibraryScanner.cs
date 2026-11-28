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
    /// <summary>Group for files whose game can't be determined.</summary>
    public const string UnsortedGame = "Unsorted";

    public static readonly IReadOnlySet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".flv", ".webm", ".avi", ".m4v",
    };

    /// <summary>Folders that don't name a game. Xbox Game Bar saves to "Captures".</summary>
    private static readonly HashSet<string> s_genericFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Captures",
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
            if (VideoExtensions.Contains(file.Extension))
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
        string game = parsed.Game ?? GameFromFolder(root, file.DirectoryName) ?? UnsortedGame;

        return new Recording(
            Path: file.FullName,
            Game: game,
            RecordedAt: parsed.RecordedAt ?? file.LastWriteTime,
            SizeBytes: file.Length,
            ModifiedUtc: file.LastWriteTimeUtc,
            Kind: parsed.Kind,
            Label: parsed.Label);
    }

    /// <summary>NVIDIA saves into "&lt;root&gt;\&lt;Game&gt;\", so the first folder below the root names the game.</summary>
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

        string firstFolder = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        if (s_genericFolders.Contains(firstFolder))
        {
            return null;
        }

        return RecordingNameParser.NormalizeGame(firstFolder);
    }
}
