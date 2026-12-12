using Branchy.Models;

namespace Branchy.Services;

public class Repository
{
    public static readonly Version MinimumGitVersion = new(2, 41);

    private readonly IGitService _git;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly LatestRead _statusRead = new();
    private readonly LatestRead _branchesRead = new();

    // 1 when the next refresh saves file times first.
    // An int because Interlocked has no exchange for a bool.
    private int _refreshIndexOnNextRefresh;

    private Repository(IGitService git, RepositoryLocation location, RepositorySnapshot snapshot)
    {
        _git = git;
        Location = location;
        Snapshot = snapshot;
    }

    public RepositoryLocation Location { get; }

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

        var location = await git.GetLocationAsync(folder);
        await RefreshIndexUnlessLockedAsync(git, location.WorkingTree);
        var snapshot = await ReadSnapshotAsync(git, location.WorkingTree);
        return new Repository(git, location, snapshot);
    }

    public Task StageAsync(FileChange change) =>
        RunAsync(AreasChangedBy.Stage, () => _git.StageAsync(Location.WorkingTree, change.Path));

    public Task UnstageAsync(FileChange change) =>
        RunAsync(AreasChangedBy.Unstage, () => _git.UnstageAsync(Location.WorkingTree, PathsOf(change)));

    public Task StageAllAsync() => RunAsync(AreasChangedBy.StageAll, () => _git.StageAllAsync(Location.WorkingTree));

    public Task UnstageAllAsync() => RunAsync(AreasChangedBy.UnstageAll, () => _git.UnstageAllAsync(Location.WorkingTree));

    public Task DiscardAsync(FileChange change) =>
        RunAsync(AreasChangedBy.Discard, () => change.Kind == FileChangeKind.Untracked
            ? _git.DeleteUntrackedAsync(Location.WorkingTree, change.Path)
            : _git.RestoreAsync(Location.WorkingTree, change.Path));

    public Task CommitAsync(string message) => RunAsync(AreasChangedBy.Commit, () => _git.CommitAsync(Location.WorkingTree, message));

    public Task SwitchAsync(string localBranchName) =>
        RunAsync(AreasChangedBy.Switch, () => _git.SwitchAsync(Location.WorkingTree, localBranchName));

    public Task PullAsync() => RunAsync(AreasChangedBy.Pull, () => _git.PullAsync(Location.WorkingTree));

    public Task PushAsync() => RunAsync(AreasChangedBy.Push, () => _git.PushAsync(Location.WorkingTree));

    public void RefreshIndexOnNextRefresh() => Interlocked.Exchange(ref _refreshIndexOnNextRefresh, 1);

    public Task RefreshAsync() =>
        Interlocked.Exchange(ref _refreshIndexOnNextRefresh, 0) == 1
            ? RunAsync(AreasChangedBy.RefreshIndex, () => RefreshIndexUnlessLockedAsync(_git, Location.WorkingTree))
            : ReadAsync(RepositoryAreas.All);

    // A diff takes no lock in the repository.
    // A slow push therefore never delays it.
    public Task<string> GetDiffAsync(FileChange change, CancellationToken cancellationToken) =>
        change.IsStaged
            ? _git.GetStagedDiffAsync(Location, change.Path, cancellationToken)
            : _git.GetUnstagedDiffAsync(Location, change.Path, cancellationToken);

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
                token => _git.GetStatusAsync(Location.WorkingTree, token),
                status => UpdateSnapshot(snapshot => snapshot with { Status = status })));
        }

        if (areas.HasFlag(RepositoryAreas.Branches))
        {
            reads.Add(_branchesRead.RunAsync(
                token => _git.GetBranchesAsync(Location.WorkingTree, token),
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
