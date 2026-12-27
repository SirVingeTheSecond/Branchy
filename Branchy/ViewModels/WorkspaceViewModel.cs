using System.ComponentModel;
using Branchy.Git;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public class WorkspaceViewModel : ViewModelBase
{
    private readonly IFileWatcherService _fileWatcher;
    private readonly BackgroundRefresher _backgroundRefresher;
    private readonly DelayedRunningText _localRunningText;
    private readonly IAsyncRelayCommand[] _remoteCommands;

    public WorkspaceViewModel(
        Repository repository,
        IFileWatcherService fileWatcher,
        Dialogs dialogs,
        TimeProvider time,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        Repository = repository;
        _fileWatcher = fileWatcher;
        _backgroundRefresher = new BackgroundRefresher(() => ReportFailuresAsync(repository.RefreshAsync), time);
        _localRunningText = new DelayedRunningText(time);
        Changes = new ChangesViewModel(repository, dialogs.Confirm, dialogs.OpenFile, errorBanner);
        Branches = new BranchesViewModel(repository, dialogs.Confirm, dialogs.AskBranchName, errorBanner);
        History = new HistoryViewModel(repository, time, errorBanner);
        Stashes = new StashesViewModel(repository, dialogs.Confirm, dialogs.AskStash, errorBanner);
        CommitFiles = new CommitFilesViewModel(repository, errorBanner);
        Diff = new DiffViewModel(repository, dialogs.Confirm, errorBanner);
        CommitMessage = new CommitMessageViewModel(repository, errorBanner);
        OperationBanner = new OperationBannerViewModel(repository, CommitMessage, dialogs.Confirm, errorBanner);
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
        History.PropertyChanged += OnHistoryPropertyChanged;
        Stashes.PropertyChanged += OnStashesPropertyChanged;
        CommitFiles.PropertyChanged += OnCommitFilesPropertyChanged;
        repository.SnapshotChanged += OnSnapshotChanged;
        repository.IsIndexInUseChanged += OnIsIndexInUseChanged;
        repository.ProgressChanged += OnProgressChanged;
        repository.LocalOperationNameChanged += OnLocalOperationNameChanged;
        _localRunningText.TextChanged += OnProgressTextChanged;
        fileWatcher.Changed += OnFilesChanged;
        fileWatcher.Watch(repository.Location);

        // The changes select the first conflicted file before the workspace listens to the selection.
        ShowSelectedDiff();
    }

    public Repository Repository { get; }

    public ChangesViewModel Changes { get; }

    public BranchesViewModel Branches { get; }

    public StashesViewModel Stashes { get; }

    public HistoryViewModel History { get; }

    public CommitFilesViewModel CommitFiles { get; }

    public bool IsWorkingTreeShown => ShownComparisons().Count == 0;

    public DiffViewModel Diff { get; }

    public CommitMessageViewModel CommitMessage { get; }

    public OperationBannerViewModel OperationBanner { get; }

    public CommandLogViewModel CommandLog { get; }

    public string BranchText
    {
        get
        {
            var head = Repository.Snapshot.Head;
            var counts = Repository.Snapshot.Status.Upstream;
            var name = head.BranchName ?? $"Detached at {head.CurrentName}";
            return $"{name} +{counts.AheadBy}/-{counts.BehindBy}";
        }
    }

    public string OperationInProgressText => OperationInProgressNames.GerundOf(Repository.Snapshot.Head.OperationInProgress);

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
        Repository.IsIndexInUseChanged -= OnIsIndexInUseChanged;
        Repository.ProgressChanged -= OnProgressChanged;
        Repository.LocalOperationNameChanged -= OnLocalOperationNameChanged;
        _localRunningText.TextChanged -= OnProgressTextChanged;
        _localRunningText.Dispose();
        Changes.Dispose();
        Branches.Dispose();
        Stashes.Dispose();
        History.Dispose();
        CommitFiles.Dispose();
        Diff.Dispose();
        CommitMessage.Dispose();
        OperationBanner.Dispose();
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

    // A command that uses the index reads the areas it changed again before it releases the index.
    // The watcher therefore ignores changes for that time.
    // A change made outside Branchy in that moment waits for the next change to be seen.
    // A push and a fetch can take minutes and the watcher keeps running beside them.
    private void OnIsIndexInUseChanged()
    {
        if (Repository.IsIndexInUse)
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

    // The diff pane follows the selected file of the pane beside it.
    // A refresh replaces the working tree files while a commit is shown and must leave its diff alone.
    private void OnChangesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChangesViewModel.SelectedChange) && IsWorkingTreeShown)
        {
            ShowSelectedDiff();
        }
    }

    private void OnCommitFilesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CommitFilesViewModel.SelectedFile) && !IsWorkingTreeShown)
        {
            ShowSelectedDiff();
        }
    }

    // The history and the stash list share the detail panes.
    // Selecting in one clears the other.
    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(HistoryViewModel.SelectedRow))
        {
            if (History.SelectedRow is not null)
            {
                Stashes.SelectedStash = null;
            }

            ShowSelection();
        }
    }

    private void OnStashesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(StashesViewModel.SelectedStash))
        {
            if (Stashes.SelectedStash is not null)
            {
                History.SelectedRow = null;
            }

            ShowSelection();
        }
    }

    private void ShowSelection()
    {
        OnPropertyChanged(nameof(IsWorkingTreeShown));
        _ = CommitFiles.ShowAsync(ShownComparisons());
        ShowSelectedDiff();
    }

    private IReadOnlyList<CommitComparison> ShownComparisons() => (Stashes.SelectedStash, History.SelectedRow) switch
    {
        ({ } stash, _) => stash.Stash.FileComparisons,
        (null, { Commit: { IsWorkingTree: false } commit }) => [commit.Comparison],
        _ => []
    };

    private void ShowSelectedDiff() =>
        _ = Diff.ShowAsync(IsWorkingTreeShown ? Changes.SelectedChange?.Source : CommitFiles.SelectedFile?.Source);
}
