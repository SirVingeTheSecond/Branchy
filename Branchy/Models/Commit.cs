namespace Branchy.Models;

/// <summary>
/// One commit as <c>git log</c> prints it, or the uncommitted changes of the working tree as the first row of the history.
/// </summary>
/// <param name="Id">The full id, 40 or 64 characters, or empty for the working tree.</param>
/// <param name="ShortId">The id as git abbreviates it.</param>
/// <param name="ParentIds">None for a root commit and for a commit at the boundary of a shallow clone.</param>
/// <param name="Labels">The branches, tags and the detached HEAD that point at the commit.</param>
public sealed record Commit(
    string Id,
    string ShortId,
    IReadOnlyList<string> ParentIds,
    string AuthorName,
    DateTimeOffset AuthorDate,
    string Subject,
    IReadOnlyList<CommitLabel> Labels)
{
    private const string WorkingTreeId = "";

    public bool IsWorkingTree => Id == WorkingTreeId;

    /// <summary>
    /// The uncommitted changes as a commit on top of HEAD, as Gittyup and Git Extensions show them.
    /// It has no parent on a branch without a commit yet.
    /// </summary>
    public static Commit WorkingTree(string? headCommitId) =>
        new(WorkingTreeId, WorkingTreeId, headCommitId is null ? [] : [headCommitId], string.Empty, DateTimeOffset.MinValue, "Uncommitted changes", []);
}

public enum CommitLabelKind
{
    LocalBranch,
    RemoteBranch,
    Tag,
    DetachedHead
}

/// <param name="Name">The short name such as "main", "origin/main" or "v1.0", or "HEAD" for a detached HEAD.</param>
/// <param name="IsHead">Whether HEAD is on this local branch or the label is the detached HEAD itself.</param>
public sealed record CommitLabel(string Name, CommitLabelKind Kind, bool IsHead)
{
    public bool IsTag => Kind == CommitLabelKind.Tag;
}
