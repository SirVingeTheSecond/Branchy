using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Branchy.Services;
using Branchy.ViewModels;
using Branchy.Views;

namespace Branchy;

public class App : Application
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

        Log.Start(AppPaths.LogsFolder);
        var settings = new JsonSettingsService(AppPaths.SettingsFile);
        var fileWatcher = new FileWatcherService();
        var errorBanner = new ErrorBannerViewModel();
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
        };

        base.OnFrameworkInitializationCompleted();
    }
}
