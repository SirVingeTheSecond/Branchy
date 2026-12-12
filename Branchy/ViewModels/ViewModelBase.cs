using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public abstract class ViewModelBase(ErrorBannerViewModel errorBanner) : ObservableObject, IDisposable
{
    public ErrorBannerViewModel ErrorBanner { get; } = errorBanner;

    public virtual void Dispose()
    {
    }

    protected IAsyncRelayCommand CreateCommand(Func<Task> execute) =>
        new AsyncRelayCommand(() => ReportFailuresAsync(execute));

    protected IAsyncRelayCommand CreateCommand(Func<CancellationToken, Task> execute) =>
        new AsyncRelayCommand(cancellationToken => ReportFailuresAsync(() => execute(cancellationToken), cancellationToken));

    protected IAsyncRelayCommand CreateCommand(Func<Task> execute, Func<bool>? canExecute = null) =>
        new AsyncRelayCommand(() => ReportFailuresAsync(execute), canExecute ?? (() => true));

    protected IAsyncRelayCommand<TParameter> CreateCommand<TParameter>(Func<TParameter, Task> execute) =>
        new AsyncRelayCommand<TParameter>(parameter => ReportFailuresAsync(() => execute(parameter!)));

    // A cancellation the user asked for through the token is not reported.
    protected async Task ReportFailuresAsync(Func<Task> execute, CancellationToken cancellationToken = default)
    {
        try
        {
            await execute();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            ErrorBanner.Report(exception);
        }
    }

    protected void NotifyWhenRunning(string propertyName, params IAsyncRelayCommand[] commands)
    {
        foreach (var command in commands)
        {
            command.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(IAsyncRelayCommand.IsRunning))
                {
                    OnPropertyChanged(propertyName);
                }
            };
        }
    }
}
