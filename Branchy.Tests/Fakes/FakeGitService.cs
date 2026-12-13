using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

/// <summary>
/// Returns the status a test sets and records the commands it receives.
/// A test can make the next command fail or hold it until the test releases it.
/// It can hold the next diff in the same way.
/// </summary>
public class FakeGitService : IGitService
{
    private static readonly Version GitVersion = new(2, 56, 1);
    private static readonly Branch MainBranch = new("main", "main", IsCurrent: true, IsRemote: false);

    public RepositoryStatus Status { get; set; } = new(new UpstreamCounts(0, 0), []);

    public RepositoryHead Head { get; set; } = new("main", CommitId: null, OperationInProgress.None);

    public string Diff { get; set; } = string.Empty;

    public List<string> Commands { get; } = [];

    public Exception? NextFailure { get; set; }

    /// <summary>
    /// Reported by the next pull or push before it is recorded.
    /// </summary>
    public GitProgress? NextProgress { get; set; }

    public TaskCompletionSource? NextCommandHold { get; set; }

    public event Action<CommandLogEntry>? CommandLogged
    {
        add { }
        remove { }
    }

    public TaskCompletionSource<string>? NextDiffHold { get; set; }

    /// <summary>
    /// The next status read waits for this status and ignores its cancellation.
    /// It stands for a git status that finishes after a newer one.
    /// </summary>
    public TaskCompletionSource<RepositoryStatus>? NextStatusHold { get; set; }

    public Task<Version> GetVersionAsync() => Task.FromResult(GitVersion);

    public async Task<RepositoryLocation> GetLocationAsync(string folder)
    {
        var gitFolder = Path.Combine(folder, ".git");
        return new RepositoryLocation(await FailOrReturnAsync(folder), gitFolder, gitFolder, IsPartialClone: false);
    }

    public Task<RepositoryStatus> GetStatusAsync(string workingTree, CancellationToken cancellationToken)
    {
        if (NextStatusHold is not { } hold)
        {
            return Task.FromResult(Status);
        }

        NextStatusHold = null;
        return hold.Task;
    }

    public Task<IReadOnlyList<Branch>> GetBranchesAsync(string workingTree, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Branch>>([MainBranch]);

    public Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken) => Task.FromResult(Head);

    public Task<string> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        HeldOrCurrentDiffAsync(cancellationToken);

    public Task<string> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        Task.FromResult(string.Empty);

    public Task PullAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemoteAsync("pull", onProgress, cancellationToken);

    public Task PushAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemoteAsync("push", onProgress, cancellationToken);

    public Task SwitchAsync(string workingTree, string localBranchName) => RecordAsync($"switch {localBranchName}");

    public Task StageAsync(string workingTree, string relativePath) => RecordAsync($"stage {relativePath}");

    public Task UnstageAsync(string workingTree, IReadOnlyList<string> relativePaths) =>
        RecordAsync($"unstage {string.Join(' ', relativePaths)}");

    public Task StageAllAsync(string workingTree) => RecordAsync("stage all");

    public Task UnstageAllAsync(string workingTree) => RecordAsync("unstage all");

    public Task RestoreAsync(string workingTree, string relativePath) => RecordAsync($"restore {relativePath}");

    public Task DeleteUntrackedAsync(string workingTree, string relativePath) => RecordAsync($"delete {relativePath}");

    public Task CommitAsync(string workingTree, string message) => RecordAsync($"commit {message}");

    public Task RefreshIndexAsync(string workingTree) => Task.CompletedTask;

    public Task AddSafeDirectoryAsync(string repositoryPath) => RecordAsync($"trust {repositoryPath}");

    private async Task RecordRemoteAsync(string command, Action<GitProgress> onProgress, CancellationToken cancellationToken)
    {
        if (NextProgress is { } step)
        {
            NextProgress = null;
            onProgress(step);
        }

        await RecordAsync(command).WaitAsync(cancellationToken);
    }

    private async Task RecordAsync(string command)
    {
        Commands.Add(command);
        if (NextCommandHold is { } hold)
        {
            NextCommandHold = null;
            await hold.Task;
        }

        await FailOrReturnAsync(command);
    }

    private Task<string> FailOrReturnAsync(string result)
    {
        if (NextFailure is { } failure)
        {
            NextFailure = null;
            return Task.FromException<string>(failure);
        }

        return Task.FromResult(result);
    }

    private Task<string> HeldOrCurrentDiffAsync(CancellationToken cancellationToken)
    {
        if (NextDiffHold is not { } hold)
        {
            return Task.FromResult(Diff);
        }

        NextDiffHold = null;
        return hold.Task.WaitAsync(cancellationToken);
    }
}
