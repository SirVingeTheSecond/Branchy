using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class ErrorBannerViewModel : ObservableObject
{
    public ErrorBannerViewModel()
    {
        DismissCommand = new RelayCommand(() => Message = null);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; private set; }

    public bool HasMessage => Message is not null;

    public IRelayCommand DismissCommand { get; }

    public void Show(string message) => Message = message;

    public void Report(Exception exception)
    {
        Log.Error("An operation failed.", exception);

        // Git and .NET start some messages in lower case.
        // Such a message reads as a fragment in the banner.
        var message = exception.Message.Trim();
        Show(message.Length == 0 ? exception.GetType().Name : char.ToUpperInvariant(message[0]) + message[1..]);
    }
}
