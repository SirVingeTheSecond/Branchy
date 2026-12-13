using System.ComponentModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public class WorkspaceViewModel : ViewModelBase
{
    // Git abbreviates a commit id to at least 7 characters.
    // A large repository can need more characters to be unique.
    // Branchy shows 7 without asking git.
    private const int ShortCommitIdLength = 7;

    private readonly IFileWatcherService _fileWatcher;
    private readonly BackgroundRefresher _backgroundRefresher;
    private readonly DelayedRunningText _localRunningText;
    private readonly IAsyncRelayCommand[] _remoteCommands;

    public WorkspaceViewModel(
        Repository repository,
        IFileWatcherService fileWatcher,
        Func<Confirmation, Task<bool>> confirm,
        Func<BranchNameRequest, Func<BranchNameAnswer, Task<string?>>, Task> askBranchName,
        TimeProvider time,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        Repository = repository;
        _fileWatcher = fileWatcher;
        _backgroundRefresher = new BackgroundRefresher(() => ReportFailuresAsync(repository.RefreshAsync), time);
        _localRunningText = new DelayedRunningText(time);
        Changes = new ChangesViewModel(repository, confirm, errorBanner);
        Branches = new BranchesViewModel(repository, confirm, askBranchName, errorBanner);
        Diff = new DiffViewModel(repository, confirm, errorBanner);
        CommitMessage = new CommitMessageViewModel(repository, errorBanner);
        CommandLog = new CommandLogViewModel(repository);

        RefreshCommand = CreateCommand(repository.RefreshAsync);
        FetchCommand = CreateCommand(cancellationToken => repository.RunAsync(GitOperation.Fetch, cancellationToken));
        PullCommand = CreateCommand(cancellationToken => repository.RunAsync(GitOperation.Pull, cancellationToken));
        PushCommand = CreateCommand(cancellationToken => repository.RunAsync(GitOperation.Push, cancellationToken));
        _remoteCommands = [FetchCommand, PullCommand, PushCommand, Branches.DeleteRemoteBranchCommand];
        CancelRemoteCommand = new RelayCommand(
            () =>
            {
                foreach (var command in _remoteCommands)
                {
                    command.Cancel();
                }
            },
            () => IsRemoteRunning);
        foreach (var command in _remoteCommands)
        {
            command.PropertyChanged += OnRemoteCommandPropertyChanged;
        }

        Changes.PropertyChanged += OnChangesPropertyChanged;
        repository.SnapshotChanged += OnSnapshotChanged;
        repository.IsBusyChanged += OnRepositoryBusyChanged;
        repository.ProgressChanged += OnProgressChanged;
        repository.LocalOperationNameChanged += OnLocalOperationNameChanged;
        _localRunningText.TextChanged += OnProgressTextChanged;
        fileWatcher.Changed += OnFilesChanged;
        fileWatcher.Watch(repository.Location);

        // The changes select the first conflicted file before the workspace listens to the selection.
        _ = Diff.ShowAsync(Changes.SelectedChange);
    }

    public Repository Repository { get; }

    public ChangesViewModel Changes { get; }

    public BranchesViewModel Branches { get; }

    public DiffViewModel Diff { get; }

    public CommitMessageViewModel CommitMessage { get; }

    public CommandLogViewModel CommandLog { get; }

    public string BranchText
    {
        get
        {
            var head = Repository.Snapshot.Head;
            var counts = Repository.Snapshot.Status.Upstream;

            // A detached HEAD always points at a commit.
            var name = head.BranchName ?? $"Detached at {head.CommitId![..ShortCommitIdLength]}";
            return $"{name} +{counts.AheadBy}/-{counts.BehindBy}";
        }
    }

    public string OperationInProgressText => Repository.Snapshot.Head.OperationInProgress switch
    {
        OperationInProgress.None => string.Empty,
        OperationInProgress.Merge => "Merging",
        OperationInProgress.Rebase => "Rebasing",
        OperationInProgress.CherryPick => "Cherry-picking",
        OperationInProgress.Revert => "Reverting",
        var operation => throw new ArgumentOutOfRangeException(nameof(OperationInProgress), operation, "Unknown operation in progress.")
    };

    public string ProgressText => Repository.Progress switch
    {
        null => _localRunningText.Text,
        { Step: null } progress => DelayedRunningText.RunningText(progress.OperationName),
        { Step: { } step } progress => $"{progress.OperationName}: {step.Title} {step.Percent}%"
    };

    public bool IsProgressVisible => Repository.Progress is not null;

    public bool IsProgressIndeterminate => Repository.Progress?.Step is null;

    public double ProgressPercent => Repository.Progress?.Step?.Percent ?? 0;

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand FetchCommand { get; }

    public IAsyncRelayCommand PullCommand { get; }

    public IAsyncRelayCommand PushCommand { get; }

    public IRelayCommand CancelRemoteCommand { get; }

    public bool IsRemoteRunning => _remoteCommands.Any(command => command.IsRunning);

    public override void Dispose()
    {
        _fileWatcher.Stop();
        _fileWatcher.Changed -= OnFilesChanged;
        _backgroundRefresher.Dispose();
        Repository.SnapshotChanged -= OnSnapshotChanged;
        Repository.IsBusyChanged -= OnRepositoryBusyChanged;
        Repository.ProgressChanged -= OnProgressChanged;
        Repository.LocalOperationNameChanged -= OnLocalOperationNameChanged;
        _localRunningText.TextChanged -= OnProgressTextChanged;
        _localRunningText.Dispose();
        Changes.Dispose();
        Branches.Dispose();
        Diff.Dispose();
        CommitMessage.Dispose();
        CommandLog.Dispose();
        Repository.Dispose();
    }

    public void SetWindowActive(bool isActive)
    {
        if (isActive && !_backgroundRefresher.IsWindowActive)
        {
            Repository.RefreshIndexOnNextRefresh();
        }

        _backgroundRefresher.SetWindowActive(isActive);
    }

    private void OnFilesChanged() => _backgroundRefresher.Request();

    // Branchy reads the areas its own command changed before the command counts as finished.
    // The watcher therefore ignores changes for that time.
    // A change made outside Branchy in that moment waits for the next change to be seen.
    private void OnRepositoryBusyChanged()
    {
        if (Repository.IsBusy)
        {
            _fileWatcher.Pause();
        }
        else
        {
            _fileWatcher.Resume();
        }
    }

    private void OnProgressChanged()
    {
        OnProgressTextChanged();
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(ProgressPercent));
    }

    private void OnLocalOperationNameChanged()
    {
        if (Repository.LocalOperationName is { } name)
        {
            _localRunningText.Start(name);
        }
        else
        {
            _localRunningText.Stop();
        }
    }

    private void OnProgressTextChanged() => OnPropertyChanged(nameof(ProgressText));

    private void OnRemoteCommandPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(IAsyncRelayCommand.IsRunning))
        {
            OnPropertyChanged(nameof(IsRemoteRunning));
            CancelRemoteCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnSnapshotChanged()
    {
        OnPropertyChanged(nameof(BranchText));
        OnPropertyChanged(nameof(OperationInProgressText));
    }

    private void OnChangesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChangesViewModel.SelectedChange))
        {
            _ = Diff.ShowAsync(Changes.SelectedChange);
        }
    }
}
