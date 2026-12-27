using Branchy.Models;

namespace Branchy.Services;

// Two git processes of Branchy never write the index or the remote branches at the same time.
// A write reads the areas it changed again before it releases its locks.
// Every member runs on the UI thread and no other thread touches the fields.
public class Repository : IDisposable
{
    // 2.41 added "diff --default-prefix" that the diff of an untracked file passes.
    // Every other option Branchy passes exists since 2.37.
    public static readonly Version MinimumGitVersion = new(2, 41);

    public const string HeadRevision = "HEAD";

    private readonly IGitService _git;
    private readonly SemaphoreSlim _remoteLock = new(1, 1);
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private readonly LatestRead _statusRead = new();
    private readonly LatestRead _branchesRead = new();
    private readonly LatestRead _headRead = new();
    private readonly LatestRead _stashesRead = new();

    private readonly List<RepositoryAreas> _pendingRereads = [];

    private bool _refreshIndexOnNextRefresh;

    private Repository(IGitService git, RepositoryLocation location, RepositorySnapshot snapshot)
    {
        _git = git;
        Location = location;
        Snapshot = snapshot;
        git.CommandLogged += OnCommandLogged;
    }

    public RepositoryLocation Location { get; }

    // Its handlers run for one change at a time in the order of the changes.
    public event Action? SnapshotChanged;

    public event Action? IsIndexInUseChanged;

    public event Action? ProgressChanged;

    public event Action? LocalOperationNameChanged;

    public event Action<CommandLogEntry>? CommandLogged;

    public RepositorySnapshot Snapshot { get; private set; }

    // One operation at a time has the index lock.
    public bool IsIndexInUse { get; private set; }

    public OperationProgress? Progress { get; private set; }

    public string? LocalOperationName { get; private set; }

    // A read of those areas that fails now is followed by a newer read.
    public bool IsRereadPending(RepositoryAreas areas)
    {
        var pending = _pendingRereads.Aggregate((RepositoryAreas)0, (union, changedAreas) => union | changedAreas);
        return (pending & areas) == areas;
    }

    public static async Task<Repository> OpenAsync(IGitService git, string folder)
    {
        var version = await git.GetVersionAsync();
        if (version < MinimumGitVersion)
        {
            throw new NotSupportedException($"Branchy needs git {MinimumGitVersion} or newer. The git on the PATH is {version}.");
        }

        var location = await git.GetLocationAsync(folder);
        await GitOperation.RefreshIndexUnlessLockedAsync(git, location.WorkingTree);
        var snapshot = await ReadSnapshotAsync(git, location);
        return new Repository(git, location, snapshot);
    }

    public async Task RunAsync(GitOperation operation, CancellationToken cancellationToken = default)
    {
        var locks = await TakeLocksAsync(operation, cancellationToken);

        // The remote lock lets one remote operation run at a time.
        // An index command that runs beside it sets only its own name and never replaces that progress.
        var showsProgress = operation.Locks.HasFlag(RepositoryLocks.Remote);
        var usesIndex = operation.Locks.HasFlag(RepositoryLocks.Index);
        if (usesIndex)
        {
            SetIsIndexInUse(true);
        }

        _pendingRereads.Add(operation.ChangedAreas);

        if (showsProgress)
        {
            SetProgress(new OperationProgress(operation.Name, Step: null));
        }
        else
        {
            SetLocalOperationName(operation.Name);
        }

        // Git reports steps on the thread that reads its output.
        // Posting them to the starting thread keeps them ahead of the end of the operation that clears the progress.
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

            _pendingRereads.Remove(operation.ChangedAreas);
            if (usesIndex)
            {
                SetIsIndexInUse(false);
            }

            foreach (var semaphore in locks)
            {
                semaphore.Release();
            }
        }
    }

    public void Dispose() => _git.CommandLogged -= OnCommandLogged;

    // A build or another tool can have touched many files while Branchy was in the background.
    public void RefreshIndexOnNextRefresh() => _refreshIndexOnNextRefresh = true;

    public Task RefreshAsync()
    {
        var refreshIndex = _refreshIndexOnNextRefresh;
        _refreshIndexOnNextRefresh = false;
        return refreshIndex ? RunAsync(GitOperation.RefreshIndex) : ReadUnlessRereadFollowsAsync(RepositoryAreas.All);
    }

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

        // SourceGit refuses HEAD before git runs because git versions differ in what they do with it.
        var invalidNameMessage = $"{typedName} is not a valid branch name.";
        if (typedName == HeadRevision)
        {
            return invalidNameMessage;
        }

        // Git expands a name such as "@{-1}" to another branch.
        return await _git.FormatBranchNameAsync(Location.WorkingTree, typedName) == typedName ? null : invalidNameMessage;
    }

    // A diff takes no lock so that a slow push never delays it.
    public Task<DiffOutput> GetDiffAsync(DiffSource source, CancellationToken cancellationToken) => source switch
    {
        DiffSource.WorkingTreeFile file => GitOperation.GetWorkingTreeDiffAsync(_git, Location, file.Change, cancellationToken),
        DiffSource.CommitFile file => _git.GetCommitDiffAsync(Location, file.Comparison, file.File, cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown diff source.")
    };

    public Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(CommitComparison comparison, CancellationToken cancellationToken) =>
        _git.GetCommitFilesAsync(Location, comparison, cancellationToken);

    public Task<string?> GetMergeToolAsync(CancellationToken cancellationToken) => _git.GetMergeToolAsync(Location.WorkingTree, cancellationToken);

    public Task<IReadOnlyList<string>> GetMergeConflictsAsync(string branchName, CancellationToken cancellationToken) =>
        _git.GetMergeConflictsAsync(Location.WorkingTree, branchName, cancellationToken);

    public Task<string?> GetMergeMessageAsync() => _git.GetMergeMessageAsync(Location);

    public Task ReadLogAsync(string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken) =>
        _git.ReadLogAsync(Location.WorkingTree, headCommitId, onCommit, cancellationToken);

    private async Task RunThenReadAsync(GitOperation operation, Action<GitProgress> onProgress, CancellationToken cancellationToken)
    {
        try
        {
            await operation.Run(_git, Location, onProgress, cancellationToken);
        }
        catch (Exception exception)
        {
            // A failed command such as a pull that stops on a conflict can still have changed the repository.
            await ReadIgnoringFailureAsync(operation.ChangedAreas);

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

        await ReadAsync(operation.ChangedAreas);
    }

    // The remote lock is always taken before the index lock.
    // Two operations therefore never each hold the lock the other waits for.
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

    private void SetIsIndexInUse(bool isInUse)
    {
        IsIndexInUse = isInUse;
        IsIndexInUseChanged?.Invoke();
    }

    private Task ReadAsync(RepositoryAreas areas) => Task.WhenAll(AreasIn(areas).Select(ReadAreaAsync));

    // A refresh reads without the locks and can run beside a write.
    // Git status fails when a write removes a file it looks at.
    // The write reads that area again when it ends and that read replaces the failed one.
    private Task ReadUnlessRereadFollowsAsync(RepositoryAreas areas) =>
        Task.WhenAll(AreasIn(areas).Select(async area =>
        {
            try
            {
                await ReadAreaAsync(area);
            }
            catch (GitException) when (IsRereadPending(area))
            {
            }
        }));

    private static IEnumerable<RepositoryAreas> AreasIn(RepositoryAreas areas) =>
        Enum.GetValues<RepositoryAreas>().Where(area => area != RepositoryAreas.All && areas.HasFlag(area));

    private Task ReadAreaAsync(RepositoryAreas area) => area switch
    {
        RepositoryAreas.Status => _statusRead.RunAsync(
            token => _git.GetStatusAsync(Location.WorkingTree, token),
            status => UpdateSnapshot(snapshot => snapshot with { Status = status })),
        RepositoryAreas.Branches => _branchesRead.RunAsync(
            token => _git.GetBranchesAsync(Location.WorkingTree, token),
            branches => UpdateSnapshot(snapshot => snapshot with { Branches = branches })),
        RepositoryAreas.Head => _headRead.RunAsync(
            token => _git.GetHeadAsync(Location, token),
            head => UpdateSnapshot(snapshot => snapshot with { Head = head })),
        RepositoryAreas.Stashes => _stashesRead.RunAsync(
            token => _git.GetStashesAsync(Location.WorkingTree, token),
            stashes => UpdateSnapshot(snapshot => snapshot with { Stashes = stashes })),
        _ => throw new ArgumentOutOfRangeException(nameof(area), area, "Each area is read on its own.")
    };

    private void UpdateSnapshot(Func<RepositorySnapshot, RepositorySnapshot> change)
    {
        Snapshot = change(Snapshot);
        SnapshotChanged?.Invoke();
    }

    // The command's own failure is the one to report.
    private async Task ReadIgnoringFailureAsync(RepositoryAreas areas)
    {
        try
        {
            await ReadAsync(areas);
        }
        catch (Exception exception) when (exception is GitException or TimeoutException or FormatException)
        {
        }
    }

    private static async Task<RepositorySnapshot> ReadSnapshotAsync(IGitService git, RepositoryLocation location)
    {
        var status = git.GetStatusAsync(location.WorkingTree, CancellationToken.None);
        var branches = git.GetBranchesAsync(location.WorkingTree, CancellationToken.None);
        var head = git.GetHeadAsync(location, CancellationToken.None);
        var stashes = git.GetStashesAsync(location.WorkingTree, CancellationToken.None);
        return new RepositorySnapshot(await status, await branches, await head, await stashes);
    }

    // The git service reports the commands of every repository.
    // Branchy runs each command in the root of its repository.
    private void OnCommandLogged(CommandLogEntry entry)
    {
        if (entry.WorkingDirectory == Location.WorkingTree)
        {
            CommandLogged?.Invoke(entry);
        }
    }
}
