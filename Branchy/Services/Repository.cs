using Branchy.Models;

namespace Branchy.Services;

public class Repository
{
    public static readonly Version MinimumGitVersion = new(2, 41);

    private readonly IGitService _git;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly LatestRead _statusRead = new();
    private readonly LatestRead _branchesRead = new();

    private bool _refreshIndexOnNextRefresh;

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
        await GitOperation.RefreshIndexUnlessLockedAsync(git, location.WorkingTree);
        var snapshot = await ReadSnapshotAsync(git, location.WorkingTree);
        return new Repository(git, location, snapshot);
    }

    public async Task RunAsync(GitOperation operation)
    {
        await _commandLock.WaitAsync();
        SetBusy(true);
        try
        {
            await RunThenPublishAsync(operation);
        }
        finally
        {
            SetBusy(false);
            _commandLock.Release();
        }
    }

    // A build or another tool can have touched many files while Branchy was in the background.
    public void RefreshIndexOnNextRefresh() => _refreshIndexOnNextRefresh = true;

    public Task RefreshAsync()
    {
        var refreshIndex = _refreshIndexOnNextRefresh;
        _refreshIndexOnNextRefresh = false;
        return refreshIndex ? RunAsync(GitOperation.RefreshIndex) : ReadAsync(RepositoryAreas.All);
    }

    // A diff takes no lock so that a slow push never delays it.
    public Task<string> GetDiffAsync(FileChange change, CancellationToken cancellationToken) =>
        change.IsStaged
            ? _git.GetStagedDiffAsync(Location, change.Path, cancellationToken)
            : _git.GetUnstagedDiffAsync(Location, change.Path, cancellationToken);

    private async Task RunThenPublishAsync(GitOperation operation)
    {
        try
        {
            await operation.Run(_git, Location);
        }
        catch
        {
            // A failed command such as a pull that stops on a conflict can still have changed the repository.
            await ReadIgnoringFailureAsync(operation.ChangedAreas);
            throw;
        }

        await ReadAsync(operation.ChangedAreas);
    }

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

    private static async Task<RepositorySnapshot> ReadSnapshotAsync(IGitService git, string path)
    {
        var status = git.GetStatusAsync(path, CancellationToken.None);
        var branches = git.GetBranchesAsync(path, CancellationToken.None);
        return new RepositorySnapshot(await status, await branches);
    }
}
