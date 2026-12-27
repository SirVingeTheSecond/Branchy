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

    public List<string> ReadWorkingTreeDiffs { get; } = [];

    public Exception? NextFailure { get; set; }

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

    public Task ReadLogAsync(string workingTree, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(RepositoryLocation location, CommitComparison comparison, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CommitFileChange>>([]);

    public Task<DiffOutput> GetCommitDiffAsync(RepositoryLocation location, CommitComparison comparison, CommitFileChange file, CancellationToken cancellationToken) =>
        Task.FromResult(new DiffOutput(Diff, IsOverLimit: false));

    public Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken) => Task.FromResult(Head);

    public Task<IReadOnlyList<Stash>> GetStashesAsync(string workingTree, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<Stash>>([]);

    public async Task<DiffOutput> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        new(await HeldOrCurrentDiffAsync(relativePath, cancellationToken), IsOverLimit: false);

    public async Task<DiffOutput> GetUntrackedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        new(await HeldOrCurrentDiffAsync(relativePath, cancellationToken), IsOverLimit: false);

    public Task<DiffOutput> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        Task.FromResult(new DiffOutput(string.Empty, IsOverLimit: false));

    public Task PullAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemoteAsync("pull", cancellationToken);

    public Task PushAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemoteAsync("push", cancellationToken);

    public Task FetchAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemoteAsync("fetch", cancellationToken);

    public Task DeleteRemoteBranchAsync(
        string workingTree, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemoteAsync($"push {remoteName} --delete {localBranchName}", cancellationToken);

    public Task SwitchAsync(string workingTree, string localBranchName) => RecordAsync($"switch {localBranchName}");

    public Task CreateBranchAsync(string workingTree, string localBranchName, string startPoint) =>
        RecordAsync($"branch {localBranchName} {startPoint}");

    public Task SwitchToNewBranchAsync(string workingTree, string localBranchName, string startPoint) =>
        RecordAsync($"switch -c {localBranchName} {startPoint}");

    public Task RenameBranchAsync(string workingTree, string localBranchName, string newLocalBranchName) =>
        RecordAsync($"branch -m {localBranchName} {newLocalBranchName}");

    public Task DeleteBranchAsync(string workingTree, string localBranchName) => RecordAsync($"branch -d {localBranchName}");

    public Task ForceDeleteBranchAsync(string workingTree, string localBranchName) => RecordAsync($"branch -D {localBranchName}");

    public Task<string?> FormatBranchNameAsync(string workingTree, string typedName) => Task.FromResult<string?>(typedName);

    public Task StageAsync(string workingTree, string relativePath) => RecordAsync($"stage {relativePath}");

    public Task UnstageAsync(string workingTree, IReadOnlyList<string> relativePaths) =>
        RecordAsync($"unstage {string.Join(' ', relativePaths)}");

    public Task StageAllAsync(string workingTree) => RecordAsync("stage all");

    public Task StagePatchAsync(string workingTree, string patch) => RecordAsync("stage patch");

    public Task UnstagePatchAsync(string workingTree, string patch) => RecordAsync("unstage patch");

    public Task DiscardPatchAsync(string workingTree, string patch) => RecordAsync("discard patch");

    public Task UnstageAllAsync(string workingTree) => RecordAsync("unstage all");

    public Task CheckoutSideAsync(string workingTree, string relativePath, ConflictSide side) =>
        RecordAsync($"checkout {side} {relativePath}");

    public Task RemoveAsync(string workingTree, string relativePath) => RecordAsync($"remove {relativePath}");

    public Task<string?> GetMergeToolAsync(string workingTree, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task RunMergeToolAsync(string workingTree, string relativePath) => RecordAsync($"mergetool {relativePath}");

    public Task<IReadOnlyList<string>> GetMergeConflictsAsync(string workingTree, string branchName, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task MergeAsync(string workingTree, string branchName) => RecordAsync($"merge {branchName}");

    public Task<string?> GetMergeMessageAsync(RepositoryLocation location) => Task.FromResult<string?>(null);

    public Task AbortAsync(string workingTree, OperationInProgress operation) => RecordAsync($"abort {operation}");

    public Task ContinueAsync(string workingTree, OperationInProgress operation) => RecordAsync($"continue {operation}");

    public Task RestoreAsync(string workingTree, string relativePath) => RecordAsync($"restore {relativePath}");

    public Task DeleteUntrackedAsync(string workingTree, string relativePath) => RecordAsync($"delete {relativePath}");

    public Task CommitAsync(string workingTree, string message) => RecordAsync($"commit {message}");

    public Task StashAsync(string workingTree, StashRequest request) => RecordAsync($"stash {request.Message}");

    public Task ApplyStashAsync(string workingTree, int stashIndex) => RecordAsync($"apply stash {stashIndex}");

    public Task PopStashAsync(string workingTree, int stashIndex) => RecordAsync($"pop stash {stashIndex}");

    public Task DropStashAsync(string workingTree, int stashIndex) => RecordAsync($"drop stash {stashIndex}");

    public Task RefreshIndexAsync(string workingTree) => Task.CompletedTask;

    public Task AddSafeDirectoryAsync(string repositoryPath) => RecordAsync($"trust {repositoryPath}");

    private Task RecordRemoteAsync(string command, CancellationToken cancellationToken) => RecordAsync(command).WaitAsync(cancellationToken);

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

    private Task<string> HeldOrCurrentDiffAsync(string relativePath, CancellationToken cancellationToken)
    {
        ReadWorkingTreeDiffs.Add(relativePath);
        if (NextDiffHold is not { } hold)
        {
            return Task.FromResult(Diff);
        }

        NextDiffHold = null;
        return hold.Task.WaitAsync(cancellationToken);
    }
}
