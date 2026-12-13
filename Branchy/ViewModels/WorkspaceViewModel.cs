using System.ComponentModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// The panels of one open repository.
/// It exists only while the repository is open.
/// It watches the repository's folders while it exists.
/// It owns the repository and disposes it.
/// </summary>
public sealed class WorkspaceViewModel : ViewModelBase
{
    private readonly IFileWatcherService _fileWatcher;
    private readonly BackgroundRefresher _backgroundRefresher;
    private readonly DelayedStatus _localStatus;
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
        _localStatus = new DelayedStatus(time);
        Changes = new ChangesViewModel(repository, dialogs.Confirm, dialogs.OpenFile, errorBanner);
        Branches = new BranchesViewModel(repository, dialogs.Confirm, dialogs.AskBranchName, errorBanner);
        History = new HistoryViewModel(repository, time, errorBanner);
        Stashes = new StashesViewModel(repository, dialogs.AskStash, dialogs.Confirm, errorBanner);
        CommitFiles = new CommitFilesViewModel(repository, errorBanner);
        Diff = new DiffViewModel(repository, dialogs.Confirm, errorBanner);
        Commit = new CommitViewModel(repository, errorBanner);
        OperationBanner = new OperationBannerViewModel(repository, Commit, dialogs.Confirm, errorBanner);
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
        NotifyWhenRunning(nameof(IsRemoteRunning), _remoteCommands);

        Changes.PropertyChanged += OnChangesPropertyChanged;
        History.PropertyChanged += OnHistoryPropertyChanged;
        CommitFiles.PropertyChanged += OnCommitFilesPropertyChanged;
        repository.SnapshotChanged += OnSnapshotChanged;
        repository.IsBusyChanged += OnRepositoryBusyChanged;
        repository.ProgressChanged += OnProgressChanged;
        repository.LocalOperationNameChanged += OnLocalOperationNameChanged;
        _localStatus.TextChanged += OnStatusChanged;
        fileWatcher.Changed += OnFolderChanged;
        fileWatcher.Watch(repository.Folders);

        // The changes select the first conflicted file before the workspace listens to the selection.
        ShowSelectedDiff();
    }

    public Repository Repository { get; }

    public ChangesViewModel Changes { get; }

    public BranchesViewModel Branches { get; }

    public StashesViewModel Stashes { get; }

    public HistoryViewModel History { get; }

    /// <summary>
    /// The files of the commit selected in the history.
    /// </summary>
    public CommitFilesViewModel CommitFiles { get; }

    /// <summary>
    /// Whether the history shows the working tree or no row is selected.
    /// The panes below the history then show the changes and the commit message instead of the files of a commit.
    /// </summary>
    public bool IsWorkingTreeShown => History.SelectedRow is null or { Commit.IsWorkingTree: true };

    public DiffViewModel Diff { get; }

    public CommitViewModel Commit { get; }

    public OperationBannerViewModel OperationBanner { get; }

    public CommandLogViewModel CommandLog { get; }

    /// <summary>
    /// The current branch and how many commits it is ahead of and behind its upstream.
    /// It reads like "main +1/-0", or like "Detached at 1a2b3c4 +0/-0" when the user detached HEAD.
    /// </summary>
    public string BranchText
    {
        get
        {
            var head = Repository.Snapshot.Head;
            var counts = Repository.Snapshot.Status.Upstream;

            // A detached HEAD always points at a commit.
            var name = head.BranchName ?? $"Detached at {head.CommitId![..RepositoryHead.ShortCommitIdLength]}";
            return $"{name} +{counts.AheadBy}/-{counts.BehindBy}";
        }
    }

    /// <summary>
    /// The operation git stopped halfway, such as "Merging".
    /// Empty when none is in progress.
    /// </summary>
    public string OperationInProgressText => OperationInProgressNames.Of(Repository.Snapshot.Head.OperationInProgress);

    /// <summary>
    /// The running remote operation and its newest step, such as "Pushing: Writing objects 45%".
    /// It is the operation's name with an ellipsis, such as "Pushing...", until git reports a step.
    /// Without a remote operation it is the text of the local one.
    /// That text appears only after <see cref="DelayedStatus.Delay"/>.
    /// </summary>
    public string StatusText => Repository.Progress switch
    {
        null => _localStatus.Text,
        { Step: null } progress => DelayedStatus.RunningText(progress.OperationName),
        { Step: { } step } progress => $"{progress.OperationName}: {step.Title} {step.Percent}%"
    };

    /// <summary>
    /// Whether a remote operation runs.
    /// A local operation shows only its text.
    /// </summary>
    public bool IsProgressVisible => Repository.Progress is not null;

    /// <summary>
    /// Whether git has not yet reported a step with a percentage.
    /// </summary>
    public bool IsProgressIndeterminate => Repository.Progress?.Step is null;

    public double ProgressPercent => Repository.Progress?.Step?.Percent ?? 0;

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand FetchCommand { get; }

    public IAsyncRelayCommand PullCommand { get; }

    public IAsyncRelayCommand PushCommand { get; }

    /// <summary>
    /// Stops a running remote command such as a pull.
    /// </summary>
    public IRelayCommand CancelRemoteCommand { get; }

    public bool IsRemoteRunning => _remoteCommands.Any(command => command.IsRunning);

    public override void Dispose()
    {
        _fileWatcher.Stop();
        _fileWatcher.Changed -= OnFolderChanged;
        _backgroundRefresher.Dispose();
        Repository.SnapshotChanged -= OnSnapshotChanged;
        Repository.IsBusyChanged -= OnRepositoryBusyChanged;
        Repository.ProgressChanged -= OnProgressChanged;
        Repository.LocalOperationNameChanged -= OnLocalOperationNameChanged;
        _localStatus.TextChanged -= OnStatusChanged;
        _localStatus.Dispose();
        Changes.Dispose();
        Branches.Dispose();
        Stashes.Dispose();
        History.Dispose();
        CommitFiles.Dispose();
        Diff.Dispose();
        Commit.Dispose();
        OperationBanner.Dispose();
        CommandLog.Dispose();
        Repository.Dispose();
    }

    /// <summary>
    /// Changes made outside Branchy are read only while the window is active.
    /// The first refresh after the window becomes active again saves file times in the index.
    /// </summary>
    public void SetWindowActive(bool isActive)
    {
        if (isActive && !_backgroundRefresher.IsWindowActive)
        {
            Repository.RefreshIndexOnNextRefresh();
        }

        _backgroundRefresher.SetWindowActive(isActive);
    }

    private void OnFolderChanged() => _backgroundRefresher.Request();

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
        OnStatusChanged();
        OnPropertyChanged(nameof(IsProgressVisible));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        OnPropertyChanged(nameof(ProgressPercent));
    }

    private void OnLocalOperationNameChanged()
    {
        if (Repository.LocalOperationName is { } name)
        {
            _localStatus.Start(name);
        }
        else
        {
            _localStatus.Stop();
        }
    }

    private void OnStatusChanged() => OnPropertyChanged(nameof(StatusText));

    protected override void OnPropertyChanged(PropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);
        if (args.PropertyName == nameof(IsRemoteRunning))
        {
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

    private void OnHistoryPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(HistoryViewModel.SelectedRow))
        {
            OnPropertyChanged(nameof(IsWorkingTreeShown));
            _ = CommitFiles.ShowAsync(IsWorkingTreeShown ? null : History.SelectedRow!.Commit);
            ShowSelectedDiff();
        }
    }

    private void ShowSelectedDiff() =>
        _ = Diff.ShowAsync(IsWorkingTreeShown ? Changes.SelectedChange?.Source : CommitFiles.SelectedFile?.Source);
}
