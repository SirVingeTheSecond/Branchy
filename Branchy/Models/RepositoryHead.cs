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
public sealed record RepositoryHead(string? BranchName, string? CommitId, OperationInProgress OperationInProgress);
