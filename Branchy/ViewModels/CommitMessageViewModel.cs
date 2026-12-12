using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class CommitMessageViewModel : ViewModelBase
{
    public CommitMessageViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        CommitCommand = CreateCommand(
            async () =>
            {
                await repository.RunAsync(GitOperation.Commit(Message));
                Message = string.Empty;
            },
            () => !string.IsNullOrWhiteSpace(Message));

        // The generated setter notifies CommitCommand and therefore runs after the command exists.
        Message = string.Empty;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    public partial string Message { get; set; }

    public IAsyncRelayCommand CommitCommand { get; }
}
