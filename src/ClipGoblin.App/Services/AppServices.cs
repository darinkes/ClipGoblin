using ClipGoblin.Core;
using ClipGoblin.Core.Library;
using ClipGoblin.Core.Tags;
using ClipGoblin.Core.YouTube;
using ClipGoblin.Media.Export;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.App.Services;

/// <summary>The app's long-lived services, created once at startup.</summary>
public sealed class AppServices : IDisposable
{
    private readonly HttpClient _httpClient = new();

    public AppServices(AppPaths paths)
    {
        Paths = paths;
        Settings = SettingsStore.Load(paths.SettingsPath);
        Database = new LibraryDatabase(paths.DatabasePath);
        MediaTools = new MpvMediaTools();
        ClipExporter = new MpvClipExporter();
        YouTubeAuthenticator = CreateYouTubeAuthenticator(paths);
        UploadQueue = CreateUploadQueue(paths, YouTubeAuthenticator);
        UploadHistory = new UploadHistory(Database, UploadQueue);
        Tags = new TagService(Database);
        ChannelReader = YouTubeAuthenticator is { } authenticator
            ? new YouTubeChannelReader(_httpClient, authenticator.GetAccessTokenAsync)
            : null;
        ForgetYouTubeDataWhenSignedOut();
    }

    public AppPaths Paths { get; }

    public AppSettings Settings { get; }

    public LibraryDatabase Database { get; }

    public MpvMediaTools MediaTools { get; }

    public IClipExporter ClipExporter { get; }

    /// <summary>Null when no YouTube client is configured; the UI then hides everything YouTube.</summary>
    public YouTubeAuthenticator? YouTubeAuthenticator { get; }

    /// <summary>Uploads one video after another and resumes them after a restart; null without a YouTube client.</summary>
    public YouTubeUploadQueue? UploadQueue { get; }

    /// <summary>Which files were uploaded with ClipGoblin, so the library can mark them.</summary>
    public UploadHistory UploadHistory { get; }

    /// <summary>The tags, their colours and the user's tag changes on single recordings.</summary>
    public TagService Tags { get; }

    /// <summary>Reads the videos on the signed-in channel; null without a YouTube client.</summary>
    public IChannelReader? ChannelReader { get; }

    /// <summary>
    /// Replay folder from the command line (--folder), used for this session only and never saved.
    /// Handy for testing with a separate folder without touching the user's settings.
    /// </summary>
    public string? SessionReplayFolder { get; set; }

    /// <summary>The folder setting in effect: the session override, else the saved setting (null = auto-detect).</summary>
    public string? EffectiveReplayFolder => SessionReplayFolder ?? Settings.ReplayFolder;

    public void SaveSettings()
    {
        SettingsStore.Save(Paths.SettingsPath, Settings);
    }

    public void Dispose()
    {
        Database.Dispose();
        _httpClient.Dispose();
    }

    /// <summary>
    /// YouTube's API rules: when the sign-in ends, what ClipGoblin got from YouTube is deleted. Starting
    /// signed out also cleans up after older versions, which kept it. Builds without a YouTube client
    /// leave the history alone, so a dev build can't wipe it.
    /// </summary>
    private void ForgetYouTubeDataWhenSignedOut()
    {
        if (YouTubeAuthenticator is not { } authenticator)
        {
            return;
        }

        if (!authenticator.IsSignedIn)
        {
            UploadHistory.Forget();
        }

        authenticator.SignedOut += (_, _) => UploadHistory.Forget();
    }

    private YouTubeAuthenticator? CreateYouTubeAuthenticator(AppPaths paths)
    {
        var client = YouTubeClientConfig.Load();
        if (client is null)
        {
            return null;
        }

        var oauth = new GoogleOAuthClient(_httpClient, client, TimeProvider.System);
        var tokenStore = new ProtectedTokenStore(Path.Combine(paths.DataDirectory, "youtube-token.bin"));
        return new YouTubeAuthenticator(oauth, tokenStore, TimeProvider.System);
    }

    private YouTubeUploadQueue? CreateUploadQueue(AppPaths paths, YouTubeAuthenticator? authenticator)
    {
        if (authenticator is null)
        {
            return null;
        }

        var uploader = new YouTubeUploader(_httpClient, authenticator.GetAccessTokenAsync, TimeProvider.System);
        return new YouTubeUploadQueue(uploader, Path.Combine(paths.DataDirectory, "uploads.json"), TimeProvider.System);
    }
}
