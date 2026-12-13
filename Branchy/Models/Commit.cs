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
    private const string WorkingTreeId = "";

    public bool IsWorkingTree => Id == WorkingTreeId;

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
