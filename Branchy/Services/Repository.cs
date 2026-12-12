using Branchy.Models;

namespace Branchy.Services;

public class Repository
{
    public static readonly Version MinimumGitVersion = new(2, 41);

    private readonly IGitService _git;
    private readonly SemaphoreSlim _commandLock = new(1, 1);

    private Repository(IGitService git, string path, RepositorySnapshot snapshot)
    {
        _git = git;
        Path = path;
        Snapshot = snapshot;
    }

    public string Path { get; }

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

    public Task StageAsync(FileChange change) => RunAsync(() => _git.StageAsync(Path, change.Path));

    public Task UnstageAsync(FileChange change) => RunAsync(() => _git.UnstageAsync(Path, PathsOf(change)));

    public Task StageAllAsync() => RunAsync(() => _git.StageAllAsync(Path));

    public Task UnstageAllAsync() => RunAsync(() => _git.UnstageAllAsync(Path));

    public Task DiscardAsync(FileChange change) =>
        RunAsync(() => change.Kind == FileChangeKind.Untracked
            ? _git.DeleteUntrackedAsync(Path, change.Path)
            : _git.RestoreAsync(Path, change.Path));

    public Task CommitAsync(string message) => RunAsync(() => _git.CommitAsync(Path, message));

    public Task SwitchAsync(string localBranchName) => RunAsync(() => _git.SwitchAsync(Path, localBranchName));

    public Task PullAsync() => RunAsync(() => _git.PullAsync(Path));

    public Task PushAsync() => RunAsync(() => _git.PushAsync(Path));

    public Task RefreshAsync() => RunAsync(() => Task.CompletedTask);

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

    private async Task RunAsync(Func<Task> command)
    {
        await _commandLock.WaitAsync();
        SetBusy(true);
        try
        {
            await RunThenPublishSnapshotAsync(command);
        }
        finally
        {
            SetBusy(false);
            _commandLock.Release();
        }
    }

    private async Task RunThenPublishSnapshotAsync(Func<Task> command)
    {
        try
        {
            await command();
        }
        catch
        {
            // A failed command such as a pull that stops on a conflict can still have changed the repository.
            await PublishSnapshotKeepingCommandFailureAsync();
            throw;
        }

        await PublishSnapshotAsync();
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

    private async Task PublishSnapshotAsync()
    {
        Snapshot = await ReadSnapshotAsync(_git, Path);
        SnapshotChanged?.Invoke();
    }

    // The command's own failure is the one to report.
    // A failure of the status read after it is therefore dropped.
    private async Task PublishSnapshotKeepingCommandFailureAsync()
    {
        try
        {
            await PublishSnapshotAsync();
        }
        catch (Exception exception) when (exception is GitException or TimeoutException or FormatException)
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
