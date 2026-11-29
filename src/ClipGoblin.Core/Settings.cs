using System.Text.Json;
using System.Text.Json.Serialization;
using ClipGoblin.Core.YouTube;

namespace ClipGoblin.Core;

/// <summary>User settings, stored as JSON next to the library database.</summary>
public sealed class AppSettings
{
    /// <summary>Overrides the auto-detected replay folder. Null means auto-detect.</summary>
    public string? ReplayFolder { get; set; }

    /// <summary>Player volume in percent (0 to 100), remembered between sessions.</summary>
    public double Volume { get; set; } = 100;

    public bool Muted { get; set; }

    /// <summary>Visibility of the last YouTube upload, offered again for the next one.</summary>
    public VideoPrivacy UploadPrivacy { get; set; } = VideoPrivacy.Unlisted;

    /// <summary>
    /// Whether ClipGoblin asks GitHub for a newer version at startup. The privacy policy promises
    /// that this can be turned off, so the update check must respect it.
    /// </summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>
    /// The user has read, on the first start, that ClipGoblin asks GitHub for updates. Until then it doesn't ask:
    /// the code signing rules want such a connection announced before it is made, with a way to turn it off.
    /// </summary>
    public bool UpdateCheckNoticeSeen { get; set; }

    /// <summary>Whether the library shows recordings as cards or as a details list.</summary>
    public LibraryLayout LibraryLayout { get; set; } = LibraryLayout.Cards;

    /// <summary>Width of a card in the library grid, in device-independent pixels.</summary>
    public double CardWidth { get; set; } = 256;

    /// <summary>
    /// The language of the user interface as a two-letter code ("en", "de"). Null follows the Windows display
    /// language, falling back to English for languages ClipGoblin doesn't have.
    /// </summary>
    public string? Language { get; set; }

    /// <summary>Where the main window was when ClipGoblin closed. Null until the first exit: then it opens centred.</summary>
    public WindowPlacement? MainWindow { get; set; }
}

/// <summary>
/// The main window's size and place in its normal (not maximised) state, plus whether it was maximised,
/// so un-maximising after a restart goes back to where the user had it.
/// </summary>
public sealed class WindowPlacement
{
    /// <summary>Left edge on the virtual desktop, in physical pixels (negative on a monitor left of the main one).</summary>
    public int X { get; set; }

    /// <summary>Top edge on the virtual desktop, in physical pixels.</summary>
    public int Y { get; set; }

    /// <summary>Width of the window's content, in device-independent pixels.</summary>
    public double Width { get; set; }

    /// <summary>Height of the window's content, in device-independent pixels.</summary>
    public double Height { get; set; }

    public bool IsMaximized { get; set; }
}

public enum LibraryLayout
{
    Cards,
    Details,
}

public static class SettingsStore
{
    public static AppSettings Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            AppSettings? settings = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings);
            return settings ?? new AppSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // A broken settings file must never keep the app from starting.
            return new AppSettings();
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        // Write to a temporary file first so a crash can't leave a half-written settings file.
        string temporaryPath = path + ".tmp";
        using (FileStream stream = File.Create(temporaryPath))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.AppSettings);
        }

        File.Move(temporaryPath, path, overwrite: true);
    }
}

/// <summary>Source-generated serializer, so settings work with Native AOT (no reflection).</summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
