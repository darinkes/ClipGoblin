using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.App.Views;
using ClipGoblin.Core;
using ClipGoblin.Media.Mpv;

namespace ClipGoblin.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>Composition root: creates the services and view models and wires them together.</summary>
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new AppServices(AppPaths.Default)
            {
                SessionReplayFolder = GetFolderArgument(desktop.Args ?? []),
            };
            var window = new MainWindow();
            var dialogs = new AvaloniaDialogService(window);
            var mediaLoader = new MediaLoader(services, new AvaloniaUiDispatcher());
            var library = new LibraryViewModel(services, mediaLoader, dialogs);
            var player = new PlayerViewModel(new MpvPlayer(), services.Settings);

            window.DataContext = new MainWindowViewModel(library, player, services.ClipExporter, dialogs);
            desktop.MainWindow = window;

            // Dispose mpv only after the window, and with it the GL render context, is gone.
            desktop.Exit += (_, _) =>
            {
                mediaLoader.Stop();
                player.Dispose();
                services.SaveSettings();
                services.Dispose();
            };

            library.RefreshCommand.Execute(null);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Reads "--folder &lt;path&gt;" from the command line, if present.</summary>
    private static string? GetFolderArgument(string[] args)
    {
        int index = Array.IndexOf(args, "--folder");
        bool hasValue = index >= 0 && index + 1 < args.Length;
        return hasValue ? args[index + 1] : null;
    }
}
