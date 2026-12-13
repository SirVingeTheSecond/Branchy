using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// The git commands Branchy runs.
/// Every method throws a <see cref="GitException"/> when git fails.
/// </summary>
public interface IGitService
{
    /// <summary>
    /// Raised after each command that changes a repository for the user, on the thread that awaited it.
    /// </summary>
    event Action<GitCommandRecord>? CommandLogged;

    /// <summary>
    /// Returns the version of the git on the PATH, such as 2.56.1 for "git version 2.56.1.windows.2".
    /// </summary>
    Task<Version> GetVersionAsync();

    /// <summary>
    /// Returns the folders of the repository that contains the folder.
    /// </summary>
    Task<RepositoryFolders> GetFoldersAsync(string folder);

    Task<RepositoryStatus> GetStatusAsync(string repositoryPath, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the local and the remote branches.
    /// </summary>
    Task<IReadOnlyList<Branch>> GetBranchesAsync(string repositoryPath, CancellationToken cancellationToken);

    /// <summary>
    /// Returns what HEAD points at and the operation git stopped halfway in the worktree.
    /// </summary>
    Task<RepositoryHead> GetHeadAsync(RepositoryFolders folders, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the stashes, newest first.
    /// </summary>
    Task<IReadOnlyList<StashEntry>> GetStashesAsync(string repositoryPath, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the commits of every branch, remote branch and tag and of HEAD, each after all its children.
    /// Each commit goes to <paramref name="onCommit"/> as soon as git has printed it, on a thread of the thread pool.
    /// </summary>
    /// <param name="headCommitId">The commit HEAD points at, or null on a branch without a commit yet.</param>
    Task ReadLogAsync(string repositoryPath, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the files the commit changed against its first parent, or against no file for a commit without a parent.
    /// </summary>
    Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(string repositoryPath, Commit commit, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the diff of one file the commit changed against its first parent.
    /// </summary>
    Task<DiffRead> GetCommitDiffAsync(string repositoryPath, Commit commit, CommitFileChange file, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the diff of the working tree file against the index.
    /// </summary>
    Task<DiffRead> GetUnstagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the diff of an untracked file as a new file.
    /// </summary>
    Task<DiffRead> GetUntrackedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken);

    /// <summary>
    /// Returns the diff of the file in the index against HEAD.
    /// </summary>
    Task<DiffRead> GetStagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken);

    /// <summary>
    /// Pulls into the current branch.
    /// A diverged branch is merged unless the user's git config asks for a rebase.
    /// Each step git reports goes to <paramref name="onProgress"/>.
    /// A cancellation kills git and every process it started.
    /// </summary>
    Task PullAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    /// <summary>
    /// Pushes the current branch and sets its upstream on the default remote when it has none.
    /// Each step git reports goes to <paramref name="onProgress"/>.
    /// A cancellation kills git and every process it started.
    /// </summary>
    Task PushAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    /// <summary>
    /// Deletes the branch on the remote and the remote branch that stands for it.
    /// A branch the remote no longer has is removed from the remote branches as well.
    /// Each step git reports goes to <paramref name="onProgress"/>.
    /// A cancellation kills git and every process it started.
    /// </summary>
    Task DeleteRemoteBranchAsync(
        string repositoryPath, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    /// <summary>
    /// Fetches from every remote and removes the remote branches that their remote no longer has.
    /// Each step git reports goes to <paramref name="onProgress"/>.
    /// A cancellation kills git and every process it started.
    /// </summary>
    Task FetchAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken);

    /// <summary>
    /// Switches to the local branch.
    /// A name that only a remote has creates a local branch that tracks the remote one.
    /// </summary>
    Task SwitchAsync(string repositoryPath, string localBranchName);

    /// <summary>
    /// Creates a local branch at the start point without an upstream.
    /// </summary>
    Task CreateBranchAsync(string repositoryPath, string localBranchName, string startPoint);

    /// <summary>
    /// Creates a local branch at the start point without an upstream and switches to it.
    /// </summary>
    Task SwitchToNewBranchAsync(string repositoryPath, string localBranchName, string startPoint);

    /// <summary>
    /// Renames the local branch and keeps its upstream.
    /// Git refuses a new name that another branch has.
    /// </summary>
    Task RenameBranchAsync(string repositoryPath, string localBranchName, string newLocalBranchName);

    /// <summary>
    /// Deletes the local branch.
    /// Git refuses a branch whose commits are not merged into HEAD or into its upstream.
    /// </summary>
    Task DeleteBranchAsync(string repositoryPath, string localBranchName);

    /// <summary>
    /// Deletes the local branch even when its commits are not merged anywhere.
    /// </summary>
    Task ForceDeleteBranchAsync(string repositoryPath, string localBranchName);

    /// <summary>
    /// Returns the branch name that git makes of the typed name, or null when git refuses it as a branch name.
    /// Git expands a name such as "@{-1}" to the branch it stands for.
    /// </summary>
    Task<string?> FormatBranchNameAsync(string repositoryPath, string typedName);

    Task StageAsync(string repositoryPath, string relativePath);

    Task UnstageAsync(string repositoryPath, IReadOnlyList<string> relativePaths);

    Task StageAllAsync(string repositoryPath);

    /// <summary>
    /// Applies the patch of <see cref="PatchBuilder.ForStage"/> to the index.
    /// </summary>
    Task StagePatchAsync(string repositoryPath, string patch);

    /// <summary>
    /// Applies the patch of <see cref="PatchBuilder.ForReverse"/> to the index in reverse.
    /// </summary>
    Task UnstagePatchAsync(string repositoryPath, string patch);

    /// <summary>
    /// Applies the patch of <see cref="PatchBuilder.ForReverse"/> to the working tree in reverse.
    /// </summary>
    Task DiscardPatchAsync(string repositoryPath, string patch);

    Task UnstageAllAsync(string repositoryPath);

    /// <summary>
    /// Writes the side's version of a conflicted file from the index to the working tree.
    /// The file stays conflicted until it is staged.
    /// </summary>
    Task CheckoutSideAsync(string repositoryPath, string relativePath, ConflictSide side);

    /// <summary>
    /// Deletes the file from the index and the working tree.
    /// </summary>
    Task RemoveAsync(string repositoryPath, string relativePath);

    /// <summary>
    /// Returns the value of merge.tool, or null when the git config does not set it.
    /// </summary>
    Task<string?> GetMergeToolAsync(string repositoryPath, CancellationToken cancellationToken);

    /// <summary>
    /// Runs the merge tool of merge.tool on the conflicted file and waits until the user closes it.
    /// Git stages the file when the tool reports success.
    /// </summary>
    Task RunMergeToolAsync(string repositoryPath, string relativePath);

    /// <summary>
    /// Returns the files a merge of the branch into HEAD would stop on, or none when it would merge cleanly.
    /// It reads the commits only and changes nothing.
    /// </summary>
    Task<IReadOnlyList<string>> GetMergeConflictsAsync(string repositoryPath, string branchName, CancellationToken cancellationToken);

    /// <summary>
    /// Merges the branch into HEAD with git's default message.
    /// </summary>
    Task MergeAsync(string repositoryPath, string branchName);

    /// <summary>
    /// Returns the message git prepared for the merge in progress, or null when there is none.
    /// </summary>
    Task<string?> GetMergeMessageAsync(RepositoryFolders folders);

    /// <summary>
    /// Ends the stopped operation and returns HEAD, the index and the working tree to their state before it.
    /// </summary>
    Task AbortAsync(string repositoryPath, OperationInProgress operation);

    /// <summary>
    /// Commits the resolved conflicts of the stopped operation with git's prepared message and goes on with it.
    /// </summary>
    Task ContinueAsync(string repositoryPath, OperationInProgress operation);

    /// <summary>
    /// Restores the working tree file from the index.
    /// Staged changes to the file are kept.
    /// </summary>
    Task RestoreAsync(string repositoryPath, string relativePath);

    Task DeleteUntrackedAsync(string repositoryPath, string relativePath);

    Task CommitAsync(string repositoryPath, string message);

    /// <summary>
    /// Saves the changes of the working tree and the index in a new stash and leaves the working tree clean.
    /// </summary>
    Task StashAsync(string repositoryPath, StashRequest request);

    /// <summary>
    /// Applies the stash at the index of <c>git stash list</c> to the working tree and keeps it.
    /// </summary>
    Task ApplyStashAsync(string repositoryPath, int stashIndex);

    /// <summary>
    /// Applies the stash at the index of <c>git stash list</c> to the working tree and drops it.
    /// Git keeps the stash when it stops on a conflict.
    /// </summary>
    Task PopStashAsync(string repositoryPath, int stashIndex);

    Task DropStashAsync(string repositoryPath, int stashIndex);

    /// <summary>
    /// Saves in the index the times of the files git finds unchanged.
    /// Later status reads then skip those files.
    /// </summary>
    Task RefreshIndexAsync(string repositoryPath);

    /// <summary>
    /// Adds the path to safe.directory in the user's global git config.
    /// Git then stops refusing the repository of another user with "detected dubious ownership".
    /// </summary>
    Task AddSafeDirectoryAsync(string repositoryPath);
}
