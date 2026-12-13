namespace Branchy.Models;

public record Commit(
    string Id,
    string ShortId,
    IReadOnlyList<string> ParentIds,
    string AuthorName,
    DateTimeOffset AuthorDate,
    string Subject,
    IReadOnlyList<CommitLabel> Labels);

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
