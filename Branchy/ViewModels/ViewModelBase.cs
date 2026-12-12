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

    protected IAsyncRelayCommand CreateCommand(Func<Task> execute, Func<bool>? canExecute = null) =>
        new AsyncRelayCommand(() => ReportFailuresAsync(execute), canExecute ?? (() => true));

    protected IAsyncRelayCommand<TParameter> CreateCommand<TParameter>(Func<TParameter, Task> execute) =>
        new AsyncRelayCommand<TParameter>(parameter => ReportFailuresAsync(() => execute(parameter!)));

    protected async Task ReportFailuresAsync(Func<Task> execute)
    {
        try
        {
            await execute();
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
