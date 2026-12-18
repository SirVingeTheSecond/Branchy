namespace Branchy.Models;

public enum OperationInProgress
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert
}

// BranchName is the branch being rebased during a rebase and null when the user detached HEAD.
// CommitId is null only on a branch without a commit yet.
public record RepositoryHead(string? BranchName, string? CommitId, OperationInProgress OperationInProgress, string? MergeSourceName = null)
{
    // Branchy shows 7 characters of a commit id and does not ask git for a unique length.
    // A large repository can need more characters to be unique.
    public const int ShortCommitIdLength = 7;

    public string CurrentName =>
        BranchName ?? CommitId?[..ShortCommitIdLength] ?? throw new InvalidOperationException("HEAD names neither a branch nor a commit.");
}
