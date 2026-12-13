using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

/// <summary>
/// Returns the status and branches a test sets and records the commands it receives.
/// A test can make the next command fail or hold it until the test releases it.
/// It can hold the next diff in the same way.
/// </summary>
public sealed class FakeGitService : IGitService
{
    public RepositoryStatus Status { get; set; } = new(new UpstreamCounts(0, 0), []);

    public IReadOnlyList<Branch> Branches { get; set; } = [TestBranch.Local("main", isCurrent: true)];

    public RepositoryHead Head { get; set; } = new("main", CommitId: new string('a', 40), OperationInProgress.None);

    public IReadOnlyList<StashEntry> Stashes { get; set; } = [];

    /// <summary>
    /// The commits of the log, each after its children.
    /// </summary>
    public IReadOnlyList<Commit> Commits { get; set; } = [];

    /// <summary>
    /// The next log read waits for this and ignores its cancellation before it reports its commits.
    /// It stands for a git log that finishes after a newer one.
    /// </summary>
    public TaskCompletionSource? HoldNextLog { get; set; }

    /// <summary>
    /// The next log read waits for this after it reported its commits.
    /// It stands for a git log that is still running.
    /// </summary>
    public TaskCompletionSource? HoldNextLogEnd { get; set; }

    /// <summary>
    /// Thrown by the next log read after it reported its commits.
    /// </summary>
    public Exception? NextLogFailure { get; set; }

    public int LogReads { get; private set; }

    public string Diff { get; set; } = string.Empty;

    public string StagedDiff { get; set; } = string.Empty;

    public Version Version { get; set; } = new(2, 56, 1);

    public List<string> Commands { get; } = [];

    public Exception? NextFailure { get; set; }

    /// <summary>
    /// Reported by the next remote command before it is recorded.
    /// </summary>
    public GitProgress? NextProgress { get; set; }

    public TaskCompletionSource? HoldNextCommand { get; set; }

    public event Action<GitCommandRecord>? CommandLogged;

    public void Log(GitCommandRecord record) => CommandLogged?.Invoke(record);

    public TaskCompletionSource<string>? HoldNextDiff { get; set; }

    /// <summary>
    /// The next status read waits for this status and ignores its cancellation.
    /// It stands for a git status that finishes after a newer one.
    /// </summary>
    public TaskCompletionSource<RepositoryStatus>? HoldNextStatus { get; set; }

    public Task<Version> GetVersionAsync() => Task.FromResult(Version);

    public async Task<RepositoryFolders> GetFoldersAsync(string folder)
    {
        var gitFolder = Path.Combine(folder, ".git");
        return new RepositoryFolders(await FailOrReturn(folder), gitFolder, gitFolder);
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

    public Task<IReadOnlyList<Branch>> GetBranchesAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        return Task.FromResult(Branches);
    }

    // The commits are taken before the hold so that a held read reports the log of its own time.
    public async Task ReadLogAsync(string repositoryPath, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken)
    {
        LogReads++;
        var commits = Commits;
        if (HoldNextLog is { } hold)
        {
            HoldNextLog = null;
            await hold.Task;
        }

        foreach (var commit in commits)
        {
            onCommit(commit);
        }

        if (HoldNextLogEnd is { } holdEnd)
        {
            HoldNextLogEnd = null;
            await holdEnd.Task;
        }

        if (NextLogFailure is { } failure)
        {
            NextLogFailure = null;
            throw failure;
        }
    }

    public Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(string repositoryPath, Commit commit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CommitFileChange>>([]);

    public Task<DiffRead> GetCommitDiffAsync(string repositoryPath, Commit commit, CommitFileChange file, CancellationToken cancellationToken) =>
        Task.FromResult(new DiffRead(Diff, IsOverLimit: false));

    public Task<RepositoryHead> GetHeadAsync(RepositoryFolders folders, CancellationToken cancellationToken) => Task.FromResult(Head);

    public Task<IReadOnlyList<StashEntry>> GetStashesAsync(string repositoryPath, CancellationToken cancellationToken) => Task.FromResult(Stashes);

    public async Task<DiffRead> GetUnstagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken) =>
        new(await HeldOrCurrentDiff(cancellationToken), IsOverLimit: false);

    public async Task<DiffRead> GetUntrackedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken) =>
        new(await HeldOrCurrentDiff(cancellationToken), IsOverLimit: false);

    public Task<DiffRead> GetStagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken) =>
        Task.FromResult(new DiffRead(StagedDiff, IsOverLimit: false));

    public Task PullAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote("pull", onProgress, cancellationToken);

    public Task PushAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote("push", onProgress, cancellationToken);

    public Task FetchAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote("fetch", onProgress, cancellationToken);

    public Task DeleteRemoteBranchAsync(
        string repositoryPath, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        RecordRemote($"push {remoteName} --delete {localBranchName}", onProgress, cancellationToken);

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

    public string? MergeTool { get; set; }

    public Task<string?> GetMergeToolAsync(string repositoryPath, CancellationToken cancellationToken) => Task.FromResult(MergeTool);

    public Task RunMergeToolAsync(string repositoryPath, string relativePath) => Record($"mergetool {relativePath}");

    public Task<IReadOnlyList<string>> GetMergeConflictsAsync(string repositoryPath, string branchName, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public Task MergeAsync(string repositoryPath, string branchName) => Record($"merge {branchName}");

    public string? MergeMessage { get; set; }

    public Task<string?> GetMergeMessageAsync(RepositoryFolders folders) => Task.FromResult(MergeMessage);

    public Task AbortAsync(string repositoryPath, OperationInProgress operation) => Record($"abort {operation}");

    public Task ContinueAsync(string repositoryPath, OperationInProgress operation) => Record($"continue {operation}");

    public Task RestoreAsync(string repositoryPath, string relativePath) => Record($"restore {relativePath}");

    public Task DeleteUntrackedAsync(string repositoryPath, string relativePath) => Record($"delete {relativePath}");

    public Task CommitAsync(string repositoryPath, string message) => Record($"commit {message}");

    public Task StashAsync(string repositoryPath, StashRequest request) => Record($"stash {request.Message}");

    public Task ApplyStashAsync(string repositoryPath, int stashIndex) => Record($"apply stash {stashIndex}");

    public Task PopStashAsync(string repositoryPath, int stashIndex) => Record($"pop stash {stashIndex}");

    public Task DropStashAsync(string repositoryPath, int stashIndex) => Record($"drop stash {stashIndex}");

    public int IndexRefreshes { get; private set; }

    public Exception? NextIndexRefreshFailure { get; set; }

    // Kept apart from Commands because every open refreshes the index.
    public Task RefreshIndexAsync(string repositoryPath)
    {
        IndexRefreshes++;
        if (NextIndexRefreshFailure is not { } failure)
        {
            return Task.CompletedTask;
        }

        NextIndexRefreshFailure = null;
        return Task.FromException(failure);
    }

    public Task AddSafeDirectoryAsync(string repositoryPath) => Record($"trust {repositoryPath}");

    private async Task RecordRemote(string command, Action<GitProgress> onProgress, CancellationToken cancellationToken)
    {
        if (NextProgress is { } step)
        {
            NextProgress = null;
            onProgress(step);
        }

        await Record(command).WaitAsync(cancellationToken);
    }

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
