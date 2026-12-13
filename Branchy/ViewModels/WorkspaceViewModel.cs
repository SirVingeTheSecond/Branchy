using System.ComponentModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// The panels of one open repository.
/// It exists only while the repository is open.
/// It watches the repository's folders while it exists.
/// </summary>
public sealed class WorkspaceViewModel : ViewModelBase
{
    private readonly IFileWatcherService _fileWatcher;
    private readonly BackgroundRefresher _backgroundRefresher;

    public WorkspaceViewModel(
        Repository repository,
        IFileWatcherService fileWatcher,
        Func<string, Task<bool>> confirmDiscard,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        Repository = repository;
        _fileWatcher = fileWatcher;
        _backgroundRefresher = new BackgroundRefresher(() => ReportFailuresAsync(repository.RefreshAsync), TimeProvider.System);
        Changes = new ChangesViewModel(repository, confirmDiscard, errorBanner);
        Branches = new BranchesViewModel(repository, errorBanner);
        Diff = new DiffViewModel(repository, errorBanner);
        Commit = new CommitViewModel(repository, errorBanner);

        RefreshCommand = CreateCommand(repository.RefreshAsync);
        PullCommand = CreateCommand(cancellationToken => repository.RunAsync(GitOperation.Pull, cancellationToken));
        PushCommand = CreateCommand(cancellationToken => repository.RunAsync(GitOperation.Push, cancellationToken));
        CancelRemoteCommand = new RelayCommand(
            () =>
            {
                PullCommand.Cancel();
                PushCommand.Cancel();
            },
            () => IsRemoteRunning);
        NotifyWhenRunning(nameof(IsRemoteRunning), PullCommand, PushCommand);

        Changes.PropertyChanged += OnChangesPropertyChanged;
        repository.SnapshotChanged += OnSnapshotChanged;
        repository.IsBusyChanged += OnRepositoryBusyChanged;
        repository.ProgressChanged += OnProgressChanged;
        fileWatcher.Changed += OnFolderChanged;
        fileWatcher.Watch(repository.Folders);
    }

    public Repository Repository { get; }

    public ChangesViewModel Changes { get; }

    public BranchesViewModel Branches { get; }

    public DiffViewModel Diff { get; }

    public CommitViewModel Commit { get; }

    /// <summary>
    /// The current branch and how many commits it is ahead of and behind its upstream.
    /// It reads like "main +1/-0".
    /// </summary>
    public string BranchText
    {
        get
        {
            var branch = Repository.Snapshot.Status.Branch;
            return $"{branch.Name} +{branch.AheadBy}/-{branch.BehindBy}";
        }
    }

    /// <summary>
    /// The running remote operation and its newest step, such as "Pushing: Writing objects 45%".
    /// Empty when no remote operation runs.
    /// </summary>
    public string ProgressText => Repository.Progress switch
    {
        null => string.Empty,
        { Step: null } progress => progress.OperationName,
        { Step: { } step } progress => $"{progress.OperationName}: {step.Title} {step.Percent}%"
    };

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand PullCommand { get; }

    public IAsyncRelayCommand PushCommand { get; }

    /// <summary>
    /// Stops a running pull or push.
    /// </summary>
    public IRelayCommand CancelRemoteCommand { get; }

    public bool IsRemoteRunning => PullCommand.IsRunning || PushCommand.IsRunning;

    public override void Dispose()
    {
        _fileWatcher.Stop();
        _fileWatcher.Changed -= OnFolderChanged;
        _backgroundRefresher.Dispose();
        Repository.SnapshotChanged -= OnSnapshotChanged;
        Repository.IsBusyChanged -= OnRepositoryBusyChanged;
        Repository.ProgressChanged -= OnProgressChanged;
        Changes.Dispose();
        Branches.Dispose();
        Diff.Dispose();
        Commit.Dispose();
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

    private void OnProgressChanged() => OnPropertyChanged(nameof(ProgressText));

    protected override void OnPropertyChanged(PropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);
        if (args.PropertyName == nameof(IsRemoteRunning))
        {
            CancelRemoteCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnSnapshotChanged() => OnPropertyChanged(nameof(BranchText));

    private void OnChangesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChangesViewModel.SelectedChange))
        {
            _ = Diff.ShowAsync(Changes.SelectedChange);
        }
    }
}
