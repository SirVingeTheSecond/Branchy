using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// One open repository.
/// Every git command that writes waits until the previous one has finished.
/// Saving file times in the index counts as a write.
/// Two git processes of Branchy therefore never write the index at the same time.
/// Reads such as a diff or a refresh do not wait.
/// After each write it reads the areas the write changed before the next write starts.
/// Each area keeps only its newest read.
/// </summary>
public sealed class Repository
{
    /// <summary>
    /// The oldest git Branchy supports.
    /// Every option Branchy passes exists since 2.37.
    /// That version added push.autoSetupRemote.
    /// An older git ignores that setting silently.
    /// 2.41 adds "fetch --porcelain" that the fetch of version 1 will read.
    /// </summary>
    public static readonly Version MinimumGitVersion = new(2, 41);

    private readonly IGitService _git;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly LatestRead _statusRead = new();
    private readonly LatestRead _branchesRead = new();
    private readonly Lock _snapshotLock = new();

    // 1 when the next refresh saves file times first.
    // An int because Interlocked has no exchange for a bool.
    private int _refreshIndexOnNextRefresh;

    private Repository(IGitService git, RepositoryFolders folders, RepositorySnapshot snapshot)
    {
        _git = git;
        Folders = folders;
        Snapshot = snapshot;
    }

    public RepositoryFolders Folders { get; }

    /// <summary>
    /// The root folder of the working tree.
    /// </summary>
    public string Path => Folders.WorkingTree;

    public event Action? SnapshotChanged;

    public event Action? IsBusyChanged;

    /// <summary>
    /// The newest status and branches.
    /// </summary>
    public RepositorySnapshot Snapshot { get; private set; }

    /// <summary>
    /// Whether a git command that writes runs.
    /// </summary>
    public bool IsBusy { get; private set; }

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
        await RefreshIndexUnlessLockedAsync(git, folders.WorkingTree);
        var snapshot = await ReadSnapshotAsync(git, folders.WorkingTree);
        return new Repository(git, folders, snapshot);
    }

    public Task StageAsync(FileChange change) =>
        RunAsync(AreasChangedBy.Stage, () => _git.StageAsync(Path, change.Path));

    public Task UnstageAsync(FileChange change) =>
        RunAsync(AreasChangedBy.Unstage, () => _git.UnstageAsync(Path, PathsOf(change)));

    public Task StageAllAsync() => RunAsync(AreasChangedBy.StageAll, () => _git.StageAllAsync(Path));

    public Task UnstageAllAsync() => RunAsync(AreasChangedBy.UnstageAll, () => _git.UnstageAllAsync(Path));

    public Task DiscardAsync(FileChange change) =>
        RunAsync(AreasChangedBy.Discard, () => change.Kind == FileChangeKind.Untracked
            ? _git.DeleteUntrackedAsync(Path, change.Path)
            : _git.RestoreAsync(Path, change.Path));

    public Task CommitAsync(string message) => RunAsync(AreasChangedBy.Commit, () => _git.CommitAsync(Path, message));

    public Task SwitchAsync(string localBranchName) =>
        RunAsync(AreasChangedBy.Switch, () => _git.SwitchAsync(Path, localBranchName));

    public Task PullAsync() => RunAsync(AreasChangedBy.Pull, () => _git.PullAsync(Path));

    public Task PushAsync() => RunAsync(AreasChangedBy.Push, () => _git.PushAsync(Path));

    /// <summary>
    /// Lets the next refresh save file times in the index before it reads.
    /// A build or another tool can have touched many files while Branchy was in the background.
    /// </summary>
    public void RefreshIndexOnNextRefresh() => Interlocked.Exchange(ref _refreshIndexOnNextRefresh, 1);

    /// <summary>
    /// Reads every area again after a change made outside Branchy.
    /// </summary>
    public Task RefreshAsync() =>
        Interlocked.Exchange(ref _refreshIndexOnNextRefresh, 0) == 1
            ? RunAsync(AreasChangedBy.RefreshIndex, () => RefreshIndexUnlessLockedAsync(_git, Path))
            : ReadAsync(RepositoryArea.All);

    // A diff takes no lock in the repository.
    // A slow push therefore never delays it.
    public Task<string> GetDiffAsync(FileChange change, CancellationToken cancellationToken) =>
        change.IsStaged
            ? _git.GetStagedDiffAsync(Path, change.Path, cancellationToken)
            : _git.GetUnstagedDiffAsync(Path, change.Path, cancellationToken);

    private async Task RunAsync(RepositoryArea changes, Func<Task> command)
    {
        await _commandLock.WaitAsync();
        SetBusy(true);
        try
        {
            await RunThenPublishAsync(changes, command);
        }
        finally
        {
            SetBusy(false);
            _commandLock.Release();
        }
    }

    private async Task RunThenPublishAsync(RepositoryArea changes, Func<Task> command)
    {
        try
        {
            await command();
        }
        catch
        {
            // A failed command can still have changed the repository.
            // A pull that stops on a conflict is one example.
            await ReadKeepingCommandFailureAsync(changes);
            throw;
        }

        await ReadAsync(changes);
    }

    // A staged rename is unstaged from both of its paths.
    // Unstaging only the new path would leave the deletion of the old one staged.
    private static IReadOnlyList<string> PathsOf(FileChange change) =>
        change.OriginalPath is null ? [change.Path] : [change.Path, change.OriginalPath];

    private void SetBusy(bool isBusy)
    {
        IsBusy = isBusy;
        IsBusyChanged?.Invoke();
    }

    // The areas are read at the same time.
    private Task ReadAsync(RepositoryArea areas)
    {
        var reads = new List<Task>();
        if (areas.HasFlag(RepositoryArea.Status))
        {
            reads.Add(_statusRead.RunAsync(
                token => _git.GetStatusAsync(Path, token),
                status => UpdateSnapshot(snapshot => snapshot with { Status = status })));
        }

        if (areas.HasFlag(RepositoryArea.Branches))
        {
            reads.Add(_branchesRead.RunAsync(
                token => _git.GetBranchesAsync(Path, token),
                branches => UpdateSnapshot(snapshot => snapshot with { Branches = branches })));
        }

        return Task.WhenAll(reads);
    }

    // Two areas can finish at the same moment.
    // The lock keeps one from losing the other's change.
    private void UpdateSnapshot(Func<RepositorySnapshot, RepositorySnapshot> change)
    {
        lock (_snapshotLock)
        {
            Snapshot = change(Snapshot);
        }

        SnapshotChanged?.Invoke();
    }

    // The command's own failure is the one to report.
    // A failure of the read after it is therefore dropped.
    private async Task ReadKeepingCommandFailureAsync(RepositoryArea areas)
    {
        try
        {
            await ReadAsync(areas);
        }
        catch (GitException)
        {
        }
    }

    // Saving file times only makes later reads faster.
    // When another git keeps the index locked the reads go ahead without it.
    private static async Task RefreshIndexUnlessLockedAsync(IGitService git, string path)
    {
        try
        {
            await git.RefreshIndexAsync(path);
        }
        catch (GitException exception) when (exception.Kind == GitErrorKind.IndexLocked)
        {
        }
    }

    private static async Task<RepositorySnapshot> ReadSnapshotAsync(IGitService git, string path)
    {
        var status = git.GetStatusAsync(path, CancellationToken.None);
        var branches = git.GetBranchesAsync(path, CancellationToken.None);
        return new RepositorySnapshot(await status, await branches);
    }
}
