using Branchy.Models;

namespace Branchy.Services;

// Every method throws a GitException when git fails.
// A cancellation kills git and every process git started.
public interface IGitService
{
    // Raised after each command that changes a repository, on the thread that awaited it.
    event Action<CommandLogEntry>? CommandLogged;

    Task<Version> GetVersionAsync();

    Task<RepositoryLocation> GetLocationAsync(string folder);

    Task<RepositoryStatus> GetStatusAsync(string workingTree, CancellationToken cancellationToken);

    Task<IReadOnlyList<Branch>> GetBranchesAsync(string workingTree, CancellationToken cancellationToken);

    Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken);

    Task<IReadOnlyList<Stash>> GetStashesAsync(string workingTree, CancellationToken cancellationToken);

    // Passes each commit to onCommit on a thread of the thread pool as soon as git prints it.
    Task ReadLogAsync(string workingTree, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken);

    Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(RepositoryLocation location, CommitComparison comparison, CancellationToken cancellationToken);

    Task<DiffOutput> GetCommitDiffAsync(RepositoryLocation location, CommitComparison comparison, CommitFileChange file, CancellationToken cancellationToken);

    Task<DiffOutput> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken);

    Task<DiffOutput> GetUntrackedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken);

    Task<DiffOutput> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken);

    Task PullAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task PushAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task DeleteRemoteBranchAsync(
        string workingTree, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task FetchAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task SwitchAsync(string workingTree, string localBranchName);

    Task CreateBranchAsync(string workingTree, string localBranchName, string startPoint);

    Task SwitchToNewBranchAsync(string workingTree, string localBranchName, string startPoint);

    Task RenameBranchAsync(string workingTree, string localBranchName, string newLocalBranchName);

    Task DeleteBranchAsync(string workingTree, string localBranchName);

    Task ForceDeleteBranchAsync(string workingTree, string localBranchName);

    Task<string?> FormatBranchNameAsync(string workingTree, string typedName);

    Task StageAsync(string workingTree, string relativePath);

    Task UnstageAsync(string workingTree, IReadOnlyList<string> relativePaths);

    Task StageAllAsync(string workingTree);

    // Takes a patch of PatchBuilder.Forward.
    Task StagePatchAsync(string workingTree, string patch);

    // Takes a patch of PatchBuilder.Reverse.
    Task UnstagePatchAsync(string workingTree, string patch);

    // Takes a patch of PatchBuilder.Reverse.
    Task DiscardPatchAsync(string workingTree, string patch);

    Task UnstageAllAsync(string workingTree);

    Task CheckoutSideAsync(string workingTree, string relativePath, ConflictSide side);

    Task RemoveAsync(string workingTree, string relativePath);

    Task<string?> GetMergeToolAsync(string workingTree, CancellationToken cancellationToken);

    Task RunMergeToolAsync(string workingTree, string relativePath);

    Task<IReadOnlyList<string>> GetMergeConflictsAsync(string workingTree, string branchName, CancellationToken cancellationToken);

    Task MergeAsync(string workingTree, string branchName);

    Task<string?> GetMergeMessageAsync(RepositoryLocation location);

    Task AbortAsync(string workingTree, OperationInProgress operation);

    Task ContinueAsync(string workingTree, OperationInProgress operation);

    Task RestoreAsync(string workingTree, string relativePath);

    Task DeleteUntrackedAsync(string workingTree, string relativePath);

    Task CommitAsync(string workingTree, string message);

    Task StashAsync(string workingTree, StashRequest request);

    Task ApplyStashAsync(string workingTree, int stashIndex);

    Task PopStashAsync(string workingTree, int stashIndex);

    Task DropStashAsync(string workingTree, int stashIndex);

    // Ignores a failure of git because the reads after it work without the saved file times.
    Task RefreshIndexAsync(string workingTree);

    Task AddSafeDirectoryAsync(string repositoryPath);
}
