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

    /// <summary>
    /// Creates a command that <see cref="IAsyncRelayCommand.Cancel"/> can stop.
    /// A cancelled command reports nothing.
    /// </summary>
    protected IAsyncRelayCommand CreateCommand(Func<CancellationToken, Task> execute) =>
        new AsyncRelayCommand(cancellationToken => ReportFailuresAsync(() => execute(cancellationToken), cancellationToken));

    protected IAsyncRelayCommand CreateCommand(Func<Task> execute, Func<bool> canExecute) =>
        new AsyncRelayCommand(() => ReportFailuresAsync(execute), canExecute);

    protected IAsyncRelayCommand<TParameter> CreateCommand<TParameter>(Func<TParameter, Task> execute) =>
        new AsyncRelayCommand<TParameter>(parameter => ReportFailuresAsync(() => execute(parameter!)));

    /// <summary>
    /// Creates a command with a parameter that <see cref="IAsyncRelayCommand.Cancel"/> can stop.
    /// A cancelled command reports nothing.
    /// </summary>
    protected IAsyncRelayCommand<TParameter> CreateCommand<TParameter>(Func<TParameter, CancellationToken, Task> execute) =>
        new AsyncRelayCommand<TParameter>(
            (parameter, cancellationToken) => ReportFailuresAsync(() => execute(parameter!, cancellationToken), cancellationToken));

    /// <summary>
    /// Runs the work and reports a failure to the error banner instead of throwing it.
    /// A cancellation the user asked for through the token is not reported.
    /// </summary>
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
