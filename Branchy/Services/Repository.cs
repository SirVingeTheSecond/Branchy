using Branchy.Models;

namespace Branchy.Services;

public class Repository
{
    public static readonly Version MinimumGitVersion = new(2, 41);

    private readonly IGitService _git;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly LatestRead _statusRead = new();
    private readonly LatestRead _branchesRead = new();

    private Repository(IGitService git, string path, RepositorySnapshot snapshot)
    {
        _git = git;
        Path = path;
        Snapshot = snapshot;
    }

    public string Path { get; }

    // Its handlers run for one change at a time in the order of the changes.
    public event Action? SnapshotChanged;

    public event Action? IsBusyChanged;

    public RepositorySnapshot Snapshot { get; private set; }

    public bool IsBusy { get; private set; }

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

    public Task RefreshAsync() => ReadAsync(RepositoryAreas.All);

    // A diff takes no lock in the repository.
    // A slow push therefore never delays it.
    public Task<string> GetDiffAsync(FileChange change, CancellationToken cancellationToken) =>
        change.IsStaged
            ? _git.GetStagedDiffAsync(Path, change.Path, cancellationToken)
            : _git.GetUnstagedDiffAsync(Path, change.Path, cancellationToken);

    private async Task RunAsync(RepositoryAreas changes, Func<Task> command)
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

    private async Task RunThenPublishAsync(RepositoryAreas changes, Func<Task> command)
    {
        try
        {
            await command();
        }
        catch
        {
            // A failed command such as a pull that stops on a conflict can still have changed the repository.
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
    private Task ReadAsync(RepositoryAreas areas)
    {
        var reads = new List<Task>();
        if (areas.HasFlag(RepositoryAreas.Status))
        {
            reads.Add(_statusRead.RunAsync(
                token => _git.GetStatusAsync(Path, token),
                status => UpdateSnapshot(snapshot => snapshot with { Status = status })));
        }

        if (areas.HasFlag(RepositoryAreas.Branches))
        {
            reads.Add(_branchesRead.RunAsync(
                token => _git.GetBranchesAsync(Path, token),
                branches => UpdateSnapshot(snapshot => snapshot with { Branches = branches })));
        }

        return Task.WhenAll(reads);
    }

    private void UpdateSnapshot(Func<RepositorySnapshot, RepositorySnapshot> change)
    {
        Snapshot = change(Snapshot);
        SnapshotChanged?.Invoke();
    }

    // The command's own failure is the one to report.
    private async Task ReadKeepingCommandFailureAsync(RepositoryAreas areas)
    {
        try
        {
            await ReadAsync(areas);
        }
        catch (Exception exception) when (exception is GitException or TimeoutException or FormatException)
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
