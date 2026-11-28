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

    public static readonly IReadOnlySet<string> VideoExtensions =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mkv", ".mov", ".flv", ".webm", ".avi", ".m4v" };

    // Folders that don't name a game (Xbox Game Bar saves to "Captures").
    private static readonly HashSet<string> GenericFolders = new(StringComparer.OrdinalIgnoreCase) { "Captures" };

    public static List<Recording> Scan(string root, CancellationToken ct = default)
    {
        var result = new List<Recording>();
        if (!Directory.Exists(root)) return result;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options))
        {
            ct.ThrowIfCancellationRequested();
            if (!VideoExtensions.Contains(file.Extension)) continue;
            result.Add(FromFile(root, file));
        }
        return result;
    }

    public static Recording FromFile(string root, FileInfo file)
    {
        var parsed = RecordingNameParser.Parse(System.IO.Path.GetFileNameWithoutExtension(file.Name));
        var game = parsed.Game ?? GameFromFolder(root, file.DirectoryName) ?? UnsortedGame;
        return new Recording(
            file.FullName,
            game,
            parsed.RecordedAt ?? file.LastWriteTime,
            file.Length,
            file.LastWriteTimeUtc,
            parsed.Kind,
            parsed.Label);
    }

    /// <summary>NVIDIA saves into "&lt;root&gt;\&lt;Game&gt;\": use the first folder below the root.</summary>
    private static string? GameFromFolder(string root, string? directory)
    {
        if (directory is null) return null;
        var relative = System.IO.Path.GetRelativePath(root, directory);
        if (relative == "." || relative.StartsWith("..", StringComparison.Ordinal)) return null;

        var first = relative.Split(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar)[0];
        return GenericFolders.Contains(first) ? null : RecordingNameParser.NormalizeGame(first);
    }
}
