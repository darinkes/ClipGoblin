using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Media.Export;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup.</summary>
public sealed class AppServices : IDisposable
{
    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsStore.Load(paths.SettingsPath);
        Database = new LibraryDatabase(paths.DatabasePath);
        MediaTools = new MpvMediaTools();
        ClipExporter = new MpvClipExporter();
    }

    public AppPaths Paths { get; }
    public AppSettings Settings { get; }
    public LibraryDatabase Database { get; }
    public MpvMediaTools MediaTools { get; }
    public IClipExporter ClipExporter { get; }

    /// <summary>
    /// Replay folder from the command line (--folder), used for this session only and never saved.
    /// Handy for testing with a separate folder without touching the user's settings.
    /// </summary>
    public string? SessionReplayFolder { get; set; }

    /// <summary>The folder setting in effect: the session override, else the saved setting (null = auto-detect).</summary>
    public string? EffectiveReplayFolder => SessionReplayFolder ?? Settings.ReplayFolder;

    public void SaveSettings() => SettingsStore.Save(Paths.SettingsPath, Settings);

    public void Dispose() => Database.Dispose();
}
