namespace Branchy.Models;

/// <summary>
/// An operation that git stopped halfway, for a conflict or for an edit, until the user continues or aborts it.
/// </summary>
public enum OperationInProgress
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert
}

/// <summary>
/// What HEAD points at and the operation that is stopped halfway.
/// </summary>
/// <param name="BranchName">The short name of the branch HEAD is on, such as "main".
/// During a rebase it is the branch being rebased.
/// Git detaches HEAD for the rebase.
/// It is null when the user detached HEAD.</param>
/// <param name="CommitId">The full id of the commit HEAD points at.
/// It is null only on a branch without a commit yet.</param>
/// <param name="MergeSourceName">The short name of the branch at the commit that MERGE_HEAD names, such as "feature" or "origin/main".
/// It is the commit id of <see cref="ShortCommitIdLength"/> characters when no branch is at that commit.
/// It is null unless <paramref name="OperationInProgress"/> is <see cref="OperationInProgress.Merge"/>.</param>
public sealed record RepositoryHead(string? BranchName, string? CommitId, OperationInProgress OperationInProgress, string? MergeSourceName = null)
{
    /// <summary>
    /// The length of a commit id Branchy shows.
    /// Git abbreviates a commit id to at least 7 characters.
    /// A large repository can need more characters to be unique.
    /// Branchy shows 7 without asking git.
    /// </summary>
    public const int ShortCommitIdLength = 7;

    /// <summary>
    /// The branch HEAD is on, or the short id of the commit a detached HEAD points at.
    /// </summary>
    public string CurrentName =>
        BranchName ?? CommitId?[..ShortCommitIdLength] ?? throw new InvalidOperationException("HEAD names neither a branch nor a commit.");
}
