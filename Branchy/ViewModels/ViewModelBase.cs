using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Creates the commands of a view model.
/// A command reports its failures to the error banner instead of throwing them into the UI.
/// </summary>
public abstract class ViewModelBase(ErrorBannerViewModel errorBanner) : ObservableObject, IDisposable
{
    public ErrorBannerViewModel ErrorBanner { get; } = errorBanner;

    public virtual void Dispose()
    {
    }

    protected IAsyncRelayCommand CreateCommand(Func<Task> execute) =>
        new AsyncRelayCommand(() => ReportFailuresAsync(execute));

    protected IAsyncRelayCommand CreateCommand(Func<Task> execute, Func<bool> canExecute) =>
        new AsyncRelayCommand(() => ReportFailuresAsync(execute), canExecute);

    protected IAsyncRelayCommand<TParameter> CreateCommand<TParameter>(Func<TParameter, Task> execute) =>
        new AsyncRelayCommand<TParameter>(parameter => ReportFailuresAsync(() => execute(parameter!)));

    /// <summary>
    /// Runs the work and reports a failure to the error banner instead of throwing it.
    /// </summary>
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

    /// <summary>
    /// Raises a change of the property whenever one of the commands starts or stops running.
    /// </summary>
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
