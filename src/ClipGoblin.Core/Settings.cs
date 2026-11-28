using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClipGoblin.Core;

/// <summary>User settings, stored as JSON next to the library database.</summary>
public sealed class AppSettings
{
    /// <summary>Overrides the auto-detected replay folder. Null = auto.</summary>
    public string? ReplayFolder { get; set; }
}

public static class SettingsStore
{
    public static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return new AppSettings();
            using var stream = File.OpenRead(path);
            return JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return new AppSettings();   // a broken settings file must never keep the app from starting
        }
    }

    public static void Save(string path, AppSettings settings)
    {
        var tmp = path + ".tmp";
        using (var stream = File.Create(tmp))
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.AppSettings);
        File.Move(tmp, path, overwrite: true);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
