namespace ClipGoblin.Core;

/// <summary>Where ClipGoblin keeps its own data (%LOCALAPPDATA%\ClipGoblin on Windows).</summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(ThumbnailDirectory);
    }

    public static AppPaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
        "ClipGoblin"));

    public string DataDirectory { get; }

    public string ThumbnailDirectory => Path.Combine(DataDirectory, "thumbnails");

    public string DatabasePath => Path.Combine(DataDirectory, "library.db");

    public string SettingsPath => Path.Combine(DataDirectory, "settings.json");
}
