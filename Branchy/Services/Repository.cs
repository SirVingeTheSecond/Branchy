using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// One open repository.
/// Two git processes of Branchy never write the index or the remote branches at the same time.
/// After each write the areas it changed are read again before its locks are released.
/// Reads such as a diff never wait for a write.
/// Each area keeps only its newest read.
/// </summary>
public sealed class Repository : IDisposable
{
    /// <summary>
    /// The oldest git Branchy supports.
    /// 2.41 added "diff --default-prefix" that the diff of an untracked file passes.
    /// Every other option Branchy passes exists since 2.37.
    /// That version added push.autoSetupRemote.
    /// An older git ignores that setting silently.
    /// </summary>
    public static readonly Version MinimumGitVersion = new(2, 41);

    /// <summary>
    /// The revision of the commit HEAD points at.
    /// SourceGit refuses it as a branch name before git runs because git versions differ in what they do with it.
    /// </summary>
    public const string HeadRevision = "HEAD";

    private readonly IGitService _git;
    private readonly SemaphoreSlim _remoteLock = new(1, 1);
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private readonly LatestRead _statusRead = new();
    private readonly LatestRead _branchesRead = new();
    private readonly LatestRead _headRead = new();
    private readonly LatestRead _stashesRead = new();
    private readonly Lock _snapshotLock = new();
    private readonly Lock _busyLock = new();
    private readonly Lock _pendingRereadsLock = new();

    // The areas each running write reads again when it ends.
    private readonly List<RepositoryArea> _pendingRereads = [];

    // The window sets it and the next refresh clears it, both on the UI thread.
    private bool _refreshIndexOnNextRefresh;

    private int _runningOperations;

    private Repository(IGitService git, RepositoryFolders folders, RepositorySnapshot snapshot)
    {
        _git = git;
        Folders = folders;
        Snapshot = snapshot;
        git.CommandLogged += OnCommandLogged;
    }

    public RepositoryFolders Folders { get; }

    /// <summary>
    /// The root folder of the working tree.
    /// </summary>
    public string Path => Folders.WorkingTree;

    /// <summary>
    /// Raised after each change of <see cref="Snapshot"/>.
    /// Its handlers run for one change at a time in the order of the changes.
    /// </summary>
    public event Action? SnapshotChanged;

    public event Action? IsBusyChanged;

    public event Action? ProgressChanged;

    public event Action? LocalOperationNameChanged;

    /// <summary>
    /// Raised after each command that changed this repository for the user, on the thread that awaited it.
    /// </summary>
    public event Action<GitCommandRecord>? CommandLogged;

    /// <summary>
    /// The newest status, branches, head and stashes.
    /// </summary>
    public RepositorySnapshot Snapshot { get; private set; }

    /// <summary>
    /// Whether at least one git command that writes runs.
    /// </summary>
    public bool IsBusy { get; private set; }

    /// <summary>
    /// The remote operation that runs and the newest step git reported for it.
    /// Null when no remote operation runs.
    /// </summary>
    public OperationProgress? Progress { get; private set; }

    /// <summary>
    /// The name of the local write that runs, such as "Staging".
    /// Null when none runs.
    /// The index lock lets one run at a time.
    /// </summary>
    public string? LocalOperationName { get; private set; }

    /// <summary>
    /// Whether running writes read every one of the areas again when they end.
    /// A read of those areas that fails now is followed by a newer read.
    /// </summary>
    public bool IsReadAfterWritePending(RepositoryArea areas)
    {
        lock (_pendingRereadsLock)
        {
            var pending = _pendingRereads.Aggregate((RepositoryArea)0, (union, changes) => union | changes);
            return (pending & areas) == areas;
        }
    }

    /// <summary>
    /// Opens the repository that contains the folder.
    /// The folder can be a subfolder of the working tree.
    /// Fails with a <see cref="GitException"/> when the folder is in no repository or git does not trust its owner.
    /// Fails with a <see cref="NotSupportedException"/> when the git on the PATH is older than <see cref="MinimumGitVersion"/>.
    /// </summary>
    public static async Task<Repository> OpenAsync(IGitService git, string folder)
    {
        var version = await git.GetVersionAsync();
        if (version < MinimumGitVersion)
        {
            throw new NotSupportedException($"Branchy needs git {MinimumGitVersion} or newer. The git on the PATH is {version}.");
        }

        var folders = await git.GetFoldersAsync(folder);
        await GitOperation.RefreshIndexUnlessLockedAsync(git, folders.WorkingTree);
        var snapshot = await ReadSnapshotAsync(git, folders);
        return new Repository(git, folders, snapshot);
    }

    /// <summary>
    /// Runs the operation once the commands holding its locks have finished, then reads the areas it changed.
    /// A failed operation still reads them before its failure is thrown.
    /// An operation that stops on a conflict and leaves a merge, rebase, cherry-pick or revert in progress ends without a failure.
    /// The snapshot then shows the operation and its conflicts.
    /// A cancellation stops the wait for the locks and stops a remote command.
    /// </summary>
    public async Task RunAsync(GitOperation operation, CancellationToken cancellationToken = default)
    {
        var locks = await TakeLocksAsync(operation, cancellationToken);

        // Only a remote operation shows progress.
        // The remote lock lets one run at a time.
        // An index command that runs beside it sets only its own name and therefore never replaces that progress.
        var showsProgress = operation.Locks.HasFlag(RepositoryLocks.Remote);
        ChangeRunningOperations(1);
        ChangePendingRereads(rereads => rereads.Add(operation.Changes));

        if (showsProgress)
        {
            SetProgress(new OperationProgress(operation.Name, Step: null));
        }
        else
        {
            SetLocalOperationName(operation.Name);
        }

        // Git reports steps on the thread that reads its output.
        // They are posted to the thread that started the operation, the UI thread in the app.
        // The end of the operation is posted after them and clears the progress last.
        var startingContext = SynchronizationContext.Current;
        try
        {
            await RunThenReadAsync(
                operation,
                step => startingContext.PostOrRun(() => SetProgress(new OperationProgress(operation.Name, step))),
                cancellationToken);
        }
        finally
        {
            if (showsProgress)
            {
                SetProgress(null);
            }
            else
            {
                SetLocalOperationName(null);
            }

            ChangePendingRereads(rereads => rereads.Remove(operation.Changes));
            ChangeRunningOperations(-1);
            foreach (var semaphore in locks)
            {
                semaphore.Release();
            }
        }
    }

    public void Dispose() => _git.CommandLogged -= OnCommandLogged;

    /// <summary>
    /// Lets the next refresh save file times in the index before it reads.
    /// A build or another tool can have touched many files while Branchy was in the background.
    /// </summary>
    public void RefreshIndexOnNextRefresh() => _refreshIndexOnNextRefresh = true;

    /// <summary>
    /// Reads every area again after a change made outside Branchy.
    /// </summary>
    public Task RefreshAsync()
    {
        var refreshIndex = _refreshIndexOnNextRefresh;
        _refreshIndexOnNextRefresh = false;
        return refreshIndex ? RunAsync(GitOperation.RefreshIndex) : ReadUnlessRereadFollowsAsync(RepositoryArea.All);
    }

    /// <summary>
    /// Returns why the typed name cannot name a new local branch, or null when it can.
    /// An empty name is refused.
    /// A name that a local branch has without regard to case is refused.
    /// HEAD is refused.
    /// A name that git refuses or would expand to another, such as "@{-1}", is refused.
    /// A rename passes the name of the branch it renames.
    /// That name does not count as taken.
    /// </summary>
    public async Task<string?> ValidateBranchNameAsync(string typedName, string? renamedLocalName = null)
    {
        if (typedName.Length == 0)
        {
            return "Type a name for the branch.";
        }

        // On Windows and macOS "refs/heads/Main" and "refs/heads/main" are one file.
        var isTaken = Snapshot.Branches.Any(branch =>
            !branch.IsRemote
            && branch.LocalName != renamedLocalName
            && string.Equals(branch.LocalName, typedName, StringComparison.OrdinalIgnoreCase));
        if (isTaken)
        {
            return $"A branch named {typedName} already exists.";
        }

        var invalidName = $"{typedName} is not a valid branch name.";
        if (typedName == HeadRevision)
        {
            return invalidName;
        }

        return await _git.FormatBranchNameAsync(Path, typedName) == typedName ? null : invalidName;
    }

    // A diff takes no lock in the repository.
    // A slow push therefore never delays it.
    public Task<DiffRead> GetDiffAsync(DiffSource source, CancellationToken cancellationToken) => source switch
    {
        DiffSource.WorkingTreeFile file => ReadDiffAsync(_git, Path, file.Change, cancellationToken),
        DiffSource.CommitFile file => _git.GetCommitDiffAsync(Path, file.Commit, file.File, cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown diff source.")
    };

    public Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(Commit commit, CancellationToken cancellationToken) =>
        _git.GetCommitFilesAsync(Path, commit, cancellationToken);

    /// <summary>
    /// Returns the merge tool that the git config names in merge.tool, or null when it names none.
    /// </summary>
    public Task<string?> GetMergeToolAsync(CancellationToken cancellationToken) => _git.GetMergeToolAsync(Path, cancellationToken);

    /// <summary>
    /// Returns the files a merge of the branch would stop on.
    /// The read takes no lock.
    /// </summary>
    public Task<IReadOnlyList<string>> GetMergeConflictsAsync(string branchName, CancellationToken cancellationToken) =>
        _git.GetMergeConflictsAsync(Path, branchName, cancellationToken);

    /// <summary>
    /// Returns the message git prepared for the merge in progress, or null when there is none.
    /// </summary>
    public Task<string?> GetMergeMessageAsync() => _git.GetMergeMessageAsync(Folders);

    /// <summary>
    /// Reads the commits of the history from git's log.
    /// Each commit goes to <paramref name="onCommit"/> on a thread of the thread pool.
    /// </summary>
    /// <param name="headCommitId">The commit HEAD points at, or null on a branch without a commit yet.</param>
    public Task ReadLogAsync(string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken) =>
        _git.ReadLogAsync(Path, headCommitId, onCommit, cancellationToken);

    /// <summary>
    /// Reads the diff of the staged or unstaged change.
    /// An untracked file is shown as a new file.
    /// </summary>
    internal static Task<DiffRead> ReadDiffAsync(IGitService git, string repositoryPath, FileChange change, CancellationToken cancellationToken)
    {
        if (change.IsStaged)
        {
            return git.GetStagedDiffAsync(repositoryPath, change.Path, cancellationToken);
        }

        return change.Kind == FileChangeKind.Untracked
            ? git.GetUntrackedDiffAsync(repositoryPath, change.Path, cancellationToken)
            : git.GetUnstagedDiffAsync(repositoryPath, change.Path, cancellationToken);
    }

    private async Task RunThenReadAsync(GitOperation operation, Action<GitProgress> onProgress, CancellationToken cancellationToken)
    {
        try
        {
            await operation.Run(_git, Path, onProgress, cancellationToken);
        }
        catch (Exception exception)
        {
            // A failed command can still have changed the repository.
            // A pull that stops on a conflict is one example.
            await ReadIgnoringFailureAsync(operation.Changes);

            // The user resolves the conflicts of an operation in progress and continues it.
            // A stash pop that stops on a conflict leaves no operation in progress and its failure is thrown.
            var isConflict = exception is GitException { Kind: GitErrorKind.Conflict };
            var isOperationInProgress = Snapshot.Head.OperationInProgress != OperationInProgress.None;
            if (isConflict && isOperationInProgress)
            {
                return;
            }

            throw;
        }

        await ReadAsync(operation.Changes);
    }

    // The remote lock is always taken before the index lock.
    // Two operations therefore never each hold the lock the other waits for.
    // A wait that is cancelled releases the locks taken before it.
    private async Task<List<SemaphoreSlim>> TakeLocksAsync(GitOperation operation, CancellationToken cancellationToken)
    {
        var needed = new List<SemaphoreSlim>();
        if (operation.Locks.HasFlag(RepositoryLocks.Remote))
        {
            needed.Add(_remoteLock);
        }

        if (operation.Locks.HasFlag(RepositoryLocks.Index))
        {
            needed.Add(_indexLock);
        }

        var taken = new List<SemaphoreSlim>();
        try
        {
            foreach (var semaphore in needed)
            {
                await semaphore.WaitAsync(cancellationToken);
                taken.Add(semaphore);
            }
        }
        catch (OperationCanceledException)
        {
            taken.ForEach(semaphore => semaphore.Release());
            throw;
        }

        return taken;
    }

    private void SetProgress(OperationProgress? progress)
    {
        Progress = progress;
        ProgressChanged?.Invoke();
    }

    private void SetLocalOperationName(string? name)
    {
        LocalOperationName = name;
        LocalOperationNameChanged?.Invoke();
    }

    // A push and an index write can start and finish on different threads at the same moment.
    // The lock makes each change of the count and its event happen one at a time.
    // A handler therefore never sees the events out of order.
    private void ChangeRunningOperations(int change)
    {
        lock (_busyLock)
        {
            _runningOperations += change;
            var isBusy = _runningOperations > 0;
            if (isBusy != IsBusy)
            {
                IsBusy = isBusy;
                IsBusyChanged?.Invoke();
            }
        }
    }

    private void ChangePendingRereads(Action<List<RepositoryArea>> change)
    {
        lock (_pendingRereadsLock)
        {
            change(_pendingRereads);
        }
    }

    // The areas are read at the same time.
    private Task ReadAsync(RepositoryArea areas) => Task.WhenAll(AreasIn(areas).Select(ReadAreaAsync));

    // A refresh reads without the locks and can run beside a write.
    // A write can make a read of an area it changes fail.
    // Git status fails when a write removes a file it looks at.
    // The write reads that area again when it ends and that read replaces the failed one.
    private Task ReadUnlessRereadFollowsAsync(RepositoryArea areas) =>
        Task.WhenAll(AreasIn(areas).Select(async area =>
        {
            try
            {
                await ReadAreaAsync(area);
            }
            catch (GitException) when (IsReadAfterWritePending(area))
            {
            }
        }));

    private static IEnumerable<RepositoryArea> AreasIn(RepositoryArea areas) =>
        new[] { RepositoryArea.Status, RepositoryArea.Branches, RepositoryArea.Head, RepositoryArea.Stashes }.Where(area => areas.HasFlag(area));

    private Task ReadAreaAsync(RepositoryArea area) => area switch
    {
        RepositoryArea.Status => _statusRead.RunAsync(
            token => _git.GetStatusAsync(Path, token),
            status => UpdateSnapshot(snapshot => snapshot with { Status = status })),
        RepositoryArea.Branches => _branchesRead.RunAsync(
            token => _git.GetBranchesAsync(Path, token),
            branches => UpdateSnapshot(snapshot => snapshot with { Branches = branches })),
        RepositoryArea.Head => _headRead.RunAsync(
            token => _git.GetHeadAsync(Folders, token),
            head => UpdateSnapshot(snapshot => snapshot with { Head = head })),
        RepositoryArea.Stashes => _stashesRead.RunAsync(
            token => _git.GetStashesAsync(Path, token),
            stashes => UpdateSnapshot(snapshot => snapshot with { Stashes = stashes })),
        _ => throw new ArgumentOutOfRangeException(nameof(area), area, "Each area is read on its own.")
    };

    // Two areas can finish at the same moment on different threads.
    // The lock keeps one from losing the other's change.
    // It also lets the handlers of one change finish before the next change is made.
    // In the app every read finishes on the UI thread and the lock never waits.
    // Without a synchronization context, as in tests, the reads finish on pool threads.
    // A handler must therefore not wait for another thread that changes the snapshot.
    private void UpdateSnapshot(Func<RepositorySnapshot, RepositorySnapshot> change)
    {
        lock (_snapshotLock)
        {
            Snapshot = change(Snapshot);
            SnapshotChanged?.Invoke();
        }
    }

    // The command's own failure is the one to report.
    // A failure of the read after it is therefore dropped.
    private async Task ReadIgnoringFailureAsync(RepositoryArea areas)
    {
        try
        {
            await ReadAsync(areas);
        }
        catch (GitException)
        {
        }
    }

    private static async Task<RepositorySnapshot> ReadSnapshotAsync(IGitService git, RepositoryFolders folders)
    {
        var status = git.GetStatusAsync(folders.WorkingTree, CancellationToken.None);
        var branches = git.GetBranchesAsync(folders.WorkingTree, CancellationToken.None);
        var head = git.GetHeadAsync(folders, CancellationToken.None);
        var stashes = git.GetStashesAsync(folders.WorkingTree, CancellationToken.None);
        return new RepositorySnapshot(await status, await branches, await head, await stashes);
    }

    // Git reports the commands of every repository.
    // Branchy runs each command in the root of its repository.
    private void OnCommandLogged(GitCommandRecord record)
    {
        if (record.WorkingDirectory == Path)
        {
            CommandLogged?.Invoke(record);
        }
    }
}
