using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ClipGoblin.App.Services;
using ClipGoblin.App.ViewModels;
using ClipGoblin.App.Views;
using ClipGoblin.Core;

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
            var services = new AppServices(AppPaths.Default);
            var window = new MainWindow();
            var mediaLoader = new MediaLoader(services, new AvaloniaUiDispatcher());
            var library = new LibraryViewModel(services, mediaLoader, new AvaloniaDialogService(window));
            var player = new PlayerViewModel();

            window.DataContext = new MainWindowViewModel(library, player);
            desktop.MainWindow = window;

            // Dispose mpv only after the window, and with it the GL render context, is gone.
            desktop.Exit += (_, _) =>
            {
                mediaLoader.Stop();
                player.Dispose();
                services.Dispose();
            };

            library.RefreshCommand.Execute(null);
        }

        base.OnFrameworkInitializationCompleted();
    }
}
