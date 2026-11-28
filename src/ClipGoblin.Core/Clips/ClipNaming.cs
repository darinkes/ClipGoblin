using System.Globalization;
using ClipGoblin.Core.Library;

namespace ClipGoblin.Core.Clips;

/// <summary>Default names and places for exported clips.</summary>
public static class ClipNaming
{
    /// <summary>Clips go into this folder next to the recording they are cut from.</summary>
    public const string ClipFolderName = "Clips";

    /// <summary>
    /// For example "Battlefield V 2020.03.08 - 18.05.34.00.Clip 0m10s-0m20s". The NVIDIA-style prefix keeps
    /// game and date readable by <see cref="RecordingNameParser"/> when the clip shows up in the library.
    /// Files without a known game keep their own name.
    /// </summary>
    public static string DefaultFileName(Recording recording, ClipRange range)
    {
        string span = $"{FormatTime(range.StartSeconds)}-{FormatTime(range.EndSeconds)}";
        if (recording.Game == LibraryScanner.UnsortedGame)
        {
            return $"{Path.GetFileNameWithoutExtension(recording.Path)} Clip {span}";
        }

        string recordedAt = recording.RecordedAt.ToString("yyyy.MM.dd - HH.mm.ss", CultureInfo.InvariantCulture);
        return $"{recording.Game} {recordedAt}.00.Clip {span}";
    }

    /// <summary>
    /// "&lt;recording folder&gt;\Clips\&lt;default name&gt;.mp4", numbered " (2)", " (3)" and so on if that file exists.
    /// A clip cut from a clip stays in the same Clips folder instead of creating "Clips\Clips".
    /// </summary>
    public static string DefaultOutputPath(Recording recording, ClipRange range, Func<string, bool> fileExists)
    {
        string recordingFolder = Path.GetDirectoryName(recording.Path) ?? "";
        bool isAlreadyInClipsFolder = string.Equals(Path.GetFileName(recordingFolder), ClipFolderName, StringComparison.OrdinalIgnoreCase);
        string folder = isAlreadyInClipsFolder ? recordingFolder : Path.Combine(recordingFolder, ClipFolderName);
        string baseName = DefaultFileName(recording, range);

        string candidate = Path.Combine(folder, baseName + ".mp4");
        for (int number = 2; fileExists(candidate); number++)
        {
            candidate = Path.Combine(folder, $"{baseName} ({number}).mp4");
        }

        return candidate;
    }

    /// <summary>"0m10s", "12m05s"; Windows does not allow ':' in file names.</summary>
    private static string FormatTime(double seconds)
    {
        int wholeSeconds = (int)Math.Floor(seconds);
        return $"{wholeSeconds / 60}m{wholeSeconds % 60:00}s";
    }
}
