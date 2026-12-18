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
    private static readonly string HeadCommitId = new('a', 40);
    private static readonly Version GitVersion = new(2, 56, 1);
    private static readonly Branch MainBranch = new("main", "main", IsCurrent: true, "refs/heads/main", RemoteName: null, HeadCommitId);

    public RepositoryStatus Status { get; set; } = new(new UpstreamCounts(0, 0), []);

    public RepositoryHead Head { get; set; } = new("main", HeadCommitId, OperationInProgress.None);

    public string Diff { get; set; } = string.Empty;

    public List<string> Commands { get; } = [];

    public Exception? NextFailure { get; set; }

    public TaskCompletionSource? HoldNextCommand { get; set; }

    public event Action<GitCommandRecord>? CommandLogged
    {
        add { }
        remove { }
    }

    public TaskCompletionSource<string>? HoldNextDiff { get; set; }

    /// <summary>
    /// The next status read waits for this status and ignores its cancellation.
    /// It stands for a git status that finishes after a newer one.
    /// </summary>
    public TaskCompletionSource<RepositoryStatus>? HoldNextStatus { get; set; }

    public Task<Version> GetVersionAsync() => Task.FromResult(GitVersion);

    public async Task<RepositoryLocation> GetLocationAsync(string folder)
    {
        var gitFolder = Path.Combine(folder, ".git");
        return new RepositoryLocation(await FailOrReturn(folder), gitFolder, gitFolder, IsPartialClone: false);
    }

    public Task<RepositoryStatus> GetStatusAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        if (HoldNextStatus is not { } hold)
        {
            return Task.FromResult(Status);
        }

        HoldNextStatus = null;
        return hold.Task;
    }

    public Task<IReadOnlyList<Branch>> GetBranchesAsync(string repositoryPath, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Branch>>([MainBranch]);

    public Task ReadLogAsync(string repositoryPath, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(RepositoryLocation location, CommitComparison comparison, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CommitFileChange>>([]);

    public Task<DiffRead> GetCommitDiffAsync(RepositoryLocation location, CommitComparison comparison, CommitFileChange file, CancellationToken cancellationToken) =>
        Task.FromResult(new DiffRead(Diff, IsOverLimit: false));

    public Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken) => Task.FromResult(Head);

    public Task<IReadOnlyList<StashEntry>> GetStashesAsync(string repositoryPath, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StashEntry>>([]);

    public async Task<DiffRead> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        new(await HeldOrCurrentDiff(cancellationToken), IsOverLimit: false);

    public async Task<DiffRead> GetUntrackedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        new(await HeldOrCurrentDiff(cancellationToken), IsOverLimit: false);

    public Task<DiffRead> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        Task.FromResult(new DiffRead(string.Empty, IsOverLimit: false));

    public Task PullAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote("pull", cancellationToken);

    public Task PushAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote("push", cancellationToken);

    public Task FetchAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote("fetch", cancellationToken);

    public Task DeleteRemoteBranchAsync(
        string repositoryPath, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote($"push {remoteName} --delete {localBranchName}", cancellationToken);

    public Task SwitchAsync(string repositoryPath, string localBranchName) => Record($"switch {localBranchName}");

    public Task CreateBranchAsync(string repositoryPath, string localBranchName, string startPoint) =>
        Record($"branch {localBranchName} {startPoint}");

    public Task SwitchToNewBranchAsync(string repositoryPath, string localBranchName, string startPoint) =>
        Record($"switch -c {localBranchName} {startPoint}");

    public Task RenameBranchAsync(string repositoryPath, string localBranchName, string newLocalBranchName) =>
        Record($"branch -m {localBranchName} {newLocalBranchName}");

    public Task DeleteBranchAsync(string repositoryPath, string localBranchName) => Record($"branch -d {localBranchName}");

    public Task ForceDeleteBranchAsync(string repositoryPath, string localBranchName) => Record($"branch -D {localBranchName}");

    public Task<string?> FormatBranchNameAsync(string repositoryPath, string typedName) => Task.FromResult<string?>(typedName);

    public Task StageAsync(string repositoryPath, string relativePath) => Record($"stage {relativePath}");

    public Task UnstageAsync(string repositoryPath, IReadOnlyList<string> relativePaths) =>
        Record($"unstage {string.Join(' ', relativePaths)}");

    public Task StageAllAsync(string repositoryPath) => Record("stage all");

    public Task StagePatchAsync(string repositoryPath, string patch) => Record("stage patch");

    public Task UnstagePatchAsync(string repositoryPath, string patch) => Record("unstage patch");

    public Task DiscardPatchAsync(string repositoryPath, string patch) => Record("discard patch");

    public Task UnstageAllAsync(string repositoryPath) => Record("unstage all");

    public Task CheckoutSideAsync(string repositoryPath, string relativePath, ConflictSide side) =>
        Record($"checkout {side} {relativePath}");

    public Task RemoveAsync(string repositoryPath, string relativePath) => Record($"remove {relativePath}");

    public Task<string?> GetMergeToolAsync(string repositoryPath, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task RunMergeToolAsync(string repositoryPath, string relativePath) => Record($"mergetool {relativePath}");

    public Task<IReadOnlyList<string>> GetMergeConflictsAsync(string repositoryPath, string branchName, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task MergeAsync(string repositoryPath, string branchName) => Record($"merge {branchName}");

    public Task<string?> GetMergeMessageAsync(RepositoryLocation location) => Task.FromResult<string?>(null);

    public Task AbortAsync(string repositoryPath, OperationInProgress operation) => Record($"abort {operation}");

    public Task ContinueAsync(string repositoryPath, OperationInProgress operation) => Record($"continue {operation}");

    public Task RestoreAsync(string repositoryPath, string relativePath) => Record($"restore {relativePath}");

    public Task DeleteUntrackedAsync(string repositoryPath, string relativePath) => Record($"delete {relativePath}");

    public Task CommitAsync(string repositoryPath, string message) => Record($"commit {message}");

    public Task StashAsync(string repositoryPath, StashRequest request) => Record($"stash {request.Message}");

    public Task ApplyStashAsync(string repositoryPath, int stashIndex) => Record($"apply stash {stashIndex}");

    public Task PopStashAsync(string repositoryPath, int stashIndex) => Record($"pop stash {stashIndex}");

    public Task DropStashAsync(string repositoryPath, int stashIndex) => Record($"drop stash {stashIndex}");

    public Task RefreshIndexAsync(string repositoryPath) => Task.CompletedTask;

    public Task AddSafeDirectoryAsync(string repositoryPath) => Record($"trust {repositoryPath}");

    private Task RecordRemote(string command, CancellationToken cancellationToken) => Record(command).WaitAsync(cancellationToken);

    private async Task Record(string command)
    {
        Commands.Add(command);
        if (HoldNextCommand is { } hold)
        {
            HoldNextCommand = null;
            await hold.Task;
        }

        await FailOrReturn(command);
    }

    private Task<string> FailOrReturn(string result)
    {
        if (NextFailure is { } failure)
        {
            NextFailure = null;
            return Task.FromException<string>(failure);
        }

        return Task.FromResult(result);
    }

    private Task<string> HeldOrCurrentDiff(CancellationToken cancellationToken)
    {
        if (HoldNextDiff is not { } hold)
        {
            return Task.FromResult(Diff);
        }

        HoldNextDiff = null;
        return hold.Task.WaitAsync(cancellationToken);
    }
}
