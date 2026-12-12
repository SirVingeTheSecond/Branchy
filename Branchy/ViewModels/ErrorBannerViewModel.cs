using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Shows one message at a time until the user dismisses it.
/// A new message replaces the one on screen.
/// </summary>
public sealed partial class ErrorBannerViewModel : ObservableObject
{
    private readonly ILogService _log;

    public ErrorBannerViewModel(ILogService log)
    {
        _log = log;
        DismissCommand = new RelayCommand(() => Message = null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;

    public IRelayCommand DismissCommand { get; }

    public void Show(string message) => Message = message;

    /// <summary>
    /// Writes the failure to the log and shows its message.
    /// </summary>
    public void Report(Exception exception)
    {
        _log.Error("An operation failed.", exception);

        // Git and .NET start some messages in lower case.
        // Such a message reads as a fragment in the banner.
        var message = exception.Message.Trim();
        Show(message.Length == 0 ? exception.GetType().Name : char.ToUpperInvariant(message[0]) + message[1..]);
    }
}
