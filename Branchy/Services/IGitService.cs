using Branchy.Models;

namespace Branchy.Services;

// Every method throws a GitException when git fails.
// A cancellation kills git and every process git started.
public interface IGitService
{
    // Raised after each command that changes a repository, on the thread that awaited it.
    event Action<GitCommandRecord>? CommandLogged;

    Task<Version> GetVersionAsync();

    Task<RepositoryLocation> GetLocationAsync(string folder);

    Task<RepositoryStatus> GetStatusAsync(string repositoryPath, CancellationToken cancellationToken);

    Task<IReadOnlyList<Branch>> GetBranchesAsync(string repositoryPath, CancellationToken cancellationToken);

    Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken);

    Task<IReadOnlyList<StashEntry>> GetStashesAsync(string repositoryPath, CancellationToken cancellationToken);

    // Passes each commit to onCommit on a thread of the thread pool as soon as git prints it.
    Task ReadLogAsync(string repositoryPath, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken);

    Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(RepositoryLocation location, CommitComparison comparison, CancellationToken cancellationToken);

    Task<DiffRead> GetCommitDiffAsync(RepositoryLocation location, CommitComparison comparison, CommitFileChange file, CancellationToken cancellationToken);

    Task<DiffRead> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken);

    Task<DiffRead> GetUntrackedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken);

    Task<DiffRead> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken);

    Task PullAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task PushAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task DeleteRemoteBranchAsync(
        string repositoryPath, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task FetchAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    Task SwitchAsync(string repositoryPath, string localBranchName);

    Task CreateBranchAsync(string repositoryPath, string localBranchName, string startPoint);

    Task SwitchToNewBranchAsync(string repositoryPath, string localBranchName, string startPoint);

    Task RenameBranchAsync(string repositoryPath, string localBranchName, string newLocalBranchName);

    Task DeleteBranchAsync(string repositoryPath, string localBranchName);

    Task ForceDeleteBranchAsync(string repositoryPath, string localBranchName);

    Task<string?> FormatBranchNameAsync(string repositoryPath, string typedName);

    Task StageAsync(string repositoryPath, string relativePath);

    Task UnstageAsync(string repositoryPath, IReadOnlyList<string> relativePaths);

    Task StageAllAsync(string repositoryPath);

    // Takes a patch of PatchBuilder.ForStage.
    Task StagePatchAsync(string repositoryPath, string patch);

    // Takes a patch of PatchBuilder.ForReverse.
    Task UnstagePatchAsync(string repositoryPath, string patch);

    // Takes a patch of PatchBuilder.ForReverse.
    Task DiscardPatchAsync(string repositoryPath, string patch);

    Task UnstageAllAsync(string repositoryPath);

    Task CheckoutSideAsync(string repositoryPath, string relativePath, ConflictSide side);

    Task RemoveAsync(string repositoryPath, string relativePath);

    Task<string?> GetMergeToolAsync(string repositoryPath, CancellationToken cancellationToken);

    Task RunMergeToolAsync(string repositoryPath, string relativePath);

    Task<IReadOnlyList<string>> GetMergeConflictsAsync(string repositoryPath, string branchName, CancellationToken cancellationToken);

    Task MergeAsync(string repositoryPath, string branchName);

    Task<string?> GetMergeMessageAsync(RepositoryLocation location);

    Task AbortAsync(string repositoryPath, OperationInProgress operation);

    Task ContinueAsync(string repositoryPath, OperationInProgress operation);

    Task RestoreAsync(string repositoryPath, string relativePath);

    Task DeleteUntrackedAsync(string repositoryPath, string relativePath);

    Task CommitAsync(string repositoryPath, string message);

    Task StashAsync(string repositoryPath, StashRequest request);

    Task ApplyStashAsync(string repositoryPath, int stashIndex);

    Task PopStashAsync(string repositoryPath, int stashIndex);

    Task DropStashAsync(string repositoryPath, int stashIndex);

    Task RefreshIndexAsync(string repositoryPath);

    Task AddSafeDirectoryAsync(string repositoryPath);
}
