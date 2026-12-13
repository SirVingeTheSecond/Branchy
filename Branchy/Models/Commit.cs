namespace Branchy.Models;

public record Commit(
    string Id,
    string ShortId,
    IReadOnlyList<string> ParentIds,
    string AuthorName,
    DateTimeOffset AuthorDate,
    string Subject,
    IReadOnlyList<CommitLabel> Labels)
{
    public const string WorkingTreeId = "";

    public bool IsWorkingTree => Id == WorkingTreeId;

    // A merge lists only what the merged branch brought, as "git show --first-parent" does.
    public CommitComparison Comparison => new(ParentIds.Count > 0 ? ParentIds[0] : null, Id);

    // Gittyup and Git Extensions show the uncommitted changes as a commit on top of HEAD as well.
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

public record CommitLabel(string Name, CommitLabelKind Kind, bool IsHead)
{
    public bool IsTag => Kind == CommitLabelKind.Tag;
}
