using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ClipGoblin.App.ViewModels;
using ClipGoblin.App.Views;

namespace ClipGoblin.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel();
            desktop.MainWindow = new MainWindow { DataContext = viewModel };

            // Dispose mpv only after the window, and with it the GL render context, is gone.
            desktop.Exit += (_, _) => viewModel.Dispose();
            viewModel.LoadNewestReplay();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
