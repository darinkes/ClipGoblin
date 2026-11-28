using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Ffmpeg;

namespace ClipGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsStore.Load(paths.SettingsPath);
        Database = new LibraryDatabase(paths.DatabasePath);
        Ffmpeg = FfmpegTools.Locate();
    }

    public AppPaths Paths { get; }
    public AppSettings Settings { get; }
    public LibraryDatabase Database { get; }
    public FfmpegTools Ffmpeg { get; }

    public void SaveSettings() => SettingsStore.Save(Paths.SettingsPath, Settings);

    public void Dispose() => Database.Dispose();
}
