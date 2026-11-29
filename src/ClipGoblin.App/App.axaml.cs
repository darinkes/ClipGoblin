using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.App.Views;
using ClipGoblin.Core;
using ClipGoblin.Core.Updates;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // Every window, dialogs included, gets the app-coloured title bar as soon as it opens.
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => WindowCaption.ApplyBrandColors(window));
    }

    /// <summary>Composition root: creates the services and view models and wires them together.</summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string[] args = desktop.Args ?? [];
            string? dataDirectory = GetArgument(args, "--data");
            AppPaths paths = dataDirectory is null ? AppPaths.Default : new AppPaths(dataDirectory);

            // First of all: views and the built-in tags read their texts once, when they are first used, and the
            // services below already use the tags. So the settings file is read once just for the language.
            string? savedLanguage = SettingsStore.Load(paths.SettingsPath).Language;
            UiLanguage.Apply(UiLanguage.Resolve(savedLanguage, UiLanguage.WindowsLanguage));

            var services = new AppServices(paths)
            {
                SessionReplayFolder = GetArgument(args, "--folder"),
            };
            bool isRestartRequested = false;
            void Restart()
            {
                isRestartRequested = true;
                desktop.Shutdown();
            }

            var window = new MainWindow();
            var placement = new WindowPlacementKeeper(window);
            placement.Restore(services.Settings.MainWindow);
            var dialogs = new AvaloniaDialogService(window);
            var uiDispatcher = new AvaloniaUiDispatcher();
            var mediaLoader = new MediaLoader(services, uiDispatcher);

            // Without a configured YouTube client both stay hidden (account null, uploads null).
            IYouTubeAccount? account = services.YouTubeAuthenticator is { } authenticator ? new YouTubeAccount(authenticator) : null;
            var youTube = new YouTubeAccountViewModel(account, dialogs.OpenInBrowser, uiDispatcher);
            UploadsViewModel? uploads = services.UploadQueue is { } queue
                ? new UploadsViewModel(queue, uiDispatcher, dialogs.OpenInBrowser)
                : null;

            // The service reads the setting before every automatic check, so turning it off takes effect at once.
            var updateService = new VelopackUpdateService(() => services.Settings.CheckForUpdates);
            var updates = new UpdateViewModel(
                updateService, services.Settings, services.SaveSettings, dialogs.OpenInBrowser, uploads, () => desktop.Shutdown());

            var library = new LibraryViewModel(services, mediaLoader, dialogs, uiDispatcher, youTube, uploads)
            {
                Updates = updates,
                ChannelReader = services.ChannelReader,
            };
            var player = new PlayerViewModel(new MpvPlayer(), services.Settings);

            var language = new LanguageSettingsViewModel(
                services.Settings, services.SaveSettings, Restart, UiLanguage.WindowsLanguage, UiLanguage.Current);
            window.DataContext = new MainWindowViewModel(library, player, services.ClipExporter, dialogs, services.Settings, language);
            desktop.MainWindow = window;

            // Dispose mpv only after the window, and with it the GL render context, is gone.
            desktop.Exit += (_, _) =>
            {
                library.Dispose();
                mediaLoader.Stop();
                player.Dispose();

                // Stopping the queue keeps a running upload queued, so it continues on the next start.
                // Blocking is acceptable here: the process is exiting.
                services.UploadQueue?.DisposeAsync().AsTask().GetAwaiter().GetResult();
                services.Settings.MainWindow = placement.Current;
                services.SaveSettings();
                services.Dispose();

                // Only now: a new instance must not start while this one still saves its uploads and settings.
                if (isRestartRequested)
                {
                    StartAgain(args);
                }
            };

            services.UploadQueue?.Start();
            library.RefreshCommand.Execute(null);
            _ = updates.CheckAtStartupAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Starts ClipGoblin again with the same arguments, so a test session stays on its test folders.</summary>
    private static void StartAgain(string[] args)
    {
        if (Environment.ProcessPath is not { } path)
        {
            return;
        }

        var startInfo = new ProcessStartInfo(path) { UseShellExecute = false };
        foreach (string argument in args)
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process.Start(startInfo);
    }

    /// <summary>
    /// Reads "--folder &lt;path&gt;" (replay folder) or "--data &lt;path&gt;" (app data instead of
    /// %LOCALAPPDATA%\ClipGoblin) from the command line. Both are for testing without touching the
    /// user's own recordings, settings or upload history.
    /// </summary>
    private static string? GetArgument(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        bool hasValue = index >= 0 && index + 1 < args.Length;
        return hasValue ? args[index + 1] : null;
    }
}
