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

    /// <summary>Whether the library shows recordings as cards or as a details list.</summary>
    public LibraryLayout LibraryLayout { get; set; } = LibraryLayout.Cards;

    /// <summary>Width of a card in the library grid, in device-independent pixels.</summary>
    public double CardWidth { get; set; } = 256;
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
