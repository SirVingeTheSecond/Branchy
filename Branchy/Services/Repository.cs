using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// One open repository.
/// Every git command for it waits until the previous one has finished.
/// Two git processes therefore never write the index at the same time.
/// After each command it reads the areas the command changed before the next command starts.
/// </summary>
public sealed class Repository
{
    /// <summary>
    /// The oldest git with every option Branchy passes.
    /// An older git ignores some of them silently, such as push.autoSetupRemote before 2.37.
    /// </summary>
    public static readonly Version MinimumGitVersion = new(2, 41);

    private readonly IGitService _git;
    private readonly SemaphoreSlim _commandLock = new(1, 1);

    private Repository(IGitService git, string path, RepositorySnapshot snapshot)
    {
        _git = git;
        Path = path;
        Snapshot = snapshot;
    }

    /// <summary>
    /// The root folder of the working tree.
    /// </summary>
    public string Path { get; }

    public event Action? SnapshotChanged;

    public event Action? IsBusyChanged;

    /// <summary>
    /// The status and branches read after the last command.
    /// </summary>
    public RepositorySnapshot Snapshot { get; private set; }

    /// <summary>
    /// Whether a git command runs.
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

        var root = await git.GetRepositoryRootAsync(folder);
        var snapshot = await ReadSnapshotAsync(git, root);
        return new Repository(git, root, snapshot);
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
    /// Reads every area again after a change made outside Branchy.
    /// </summary>
    public Task RefreshAsync() => RunAsync(AreasChangedBy.Refresh, () => Task.CompletedTask);

    public async Task<string> GetDiffAsync(FileChange change, CancellationToken cancellationToken)
    {
        await _commandLock.WaitAsync(cancellationToken);
        try
        {
            return change.IsStaged
                ? await _git.GetStagedDiffAsync(Path, change.Path, cancellationToken)
                : await _git.GetUnstagedDiffAsync(Path, change.Path, cancellationToken);
        }
        finally
        {
            _commandLock.Release();
        }
    }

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
            await PublishKeepingCommandFailureAsync(changes);
            throw;
        }

        await PublishAsync(changes);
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

    private async Task PublishAsync(RepositoryArea areas)
    {
        var snapshot = Snapshot;
        if (areas.HasFlag(RepositoryArea.Status))
        {
            snapshot = snapshot with { Status = await _git.GetStatusAsync(Path) };
        }

        if (areas.HasFlag(RepositoryArea.Branches))
        {
            snapshot = snapshot with { Branches = await _git.GetBranchesAsync(Path) };
        }

        Snapshot = snapshot;
        SnapshotChanged?.Invoke();
    }

    // The command's own failure is the one to report.
    // A failure of the read after it is therefore dropped.
    private async Task PublishKeepingCommandFailureAsync(RepositoryArea areas)
    {
        try
        {
            await PublishAsync(areas);
        }
        catch (GitException)
        {
        }
    }

    private static async Task<RepositorySnapshot> ReadSnapshotAsync(IGitService git, string path)
    {
        var status = await git.GetStatusAsync(path);
        var branches = await git.GetBranchesAsync(path);
        return new RepositorySnapshot(status, branches);
    }
}
