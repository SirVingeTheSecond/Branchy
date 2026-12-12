using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Branchy.Services;
using Branchy.ViewModels;
using Branchy.Views;

namespace Branchy;

/// <summary>
/// Creates every service once and disposes them when the app shuts down.
/// The object graph is small enough to build by hand which also keeps every dependency visible in one place.
/// </summary>
public sealed class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            throw new PlatformNotSupportedException("Branchy runs only as a desktop application.");
        }

        var log = new FileLogService(AppPaths.Logs);
        var settings = new JsonSettingsService(AppPaths.SettingsFile, log);
        var fileWatcher = new FileWatcherService();
        var errorBanner = new ErrorBannerViewModel(log);
        var viewModel = new MainWindowViewModel(
            new GitCliService(),
            new FileDialogService(),
            fileWatcher,
            new ThemeService(settings),
            settings,
            errorBanner);

        var window = new MainWindow { Settings = settings, DataContext = viewModel };
        window.Opened += (_, _) => viewModel.OpenLastRepositoryCommand.Execute(null);
        desktop.MainWindow = window;
        desktop.Exit += (_, _) =>
        {
            viewModel.Dispose();
            fileWatcher.Dispose();
            log.Dispose();
        };

        base.OnFrameworkInitializationCompleted();
    }
}
