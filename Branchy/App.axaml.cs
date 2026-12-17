using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Branchy.Services;
using Branchy.ViewModels;
using Branchy.Views;

namespace Branchy;

/// <summary>
/// Creates every service once and disposes them when the app shuts down.
/// The object graph is small enough to build by hand which also keeps every dependency visible in one place.
/// </summary>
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

        Log.Start(AppPaths.Logs);
        var settings = new JsonSettingsService(AppPaths.SettingsFile);
        var fileWatcher = new FileWatcherService();
        var errorBanner = new ErrorBannerViewModel();
        var window = new MainWindow { Settings = settings };
        var askpass = new AskpassServer(
            Environment.ProcessPath ?? throw new InvalidOperationException("Branchy cannot find its own executable."),
            prompt => Dispatcher.UIThread.InvokeAsync(() => AskpassWindow.AskAsync(window, prompt)));
        var viewModel = new MainWindowViewModel(
            new GitCliService(askpass.Variables),
            fileWatcher,
            settings,
            new Dialogs(
                confirmation => ConfirmWindow.AskAsync(window, confirmation),
                (request, submit) => BranchNameWindow.AskAsync(window, request, submit),
                window.OpenFileAsync,
                () => StashWindow.AskAsync(window),
                async () => (await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions())).FirstOrDefault()?.TryGetLocalPath()),
            TimeProvider.System,
            errorBanner);

        window.DataContext = viewModel;
        window.Opened += (_, _) => viewModel.OpenLastRepositoryCommand.Execute(null);
        desktop.MainWindow = window;
        desktop.Exit += (_, _) =>
        {
            viewModel.Dispose();
            askpass.Dispose();
            fileWatcher.Dispose();
        };

        base.OnFrameworkInitializationCompleted();
    }
}
