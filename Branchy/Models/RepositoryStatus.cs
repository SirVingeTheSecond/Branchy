namespace Branchy.Models;

public enum FileChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Untracked
}

public enum ConflictKind
{
    BothModified,
    BothAdded,
    BothDeleted,
    AddedByUs,
    AddedByThem,
    DeletedByUs,
    DeletedByThem
}

// Both the staged and the unstaged change of a renamed file have the OriginalPath.
// A conflicted file has the kind Modified and a Conflict.
public record FileChange(string Path, FileChangeKind Kind, bool IsStaged, string? OriginalPath = null, ConflictKind? Conflict = null);

// Both are 0 for a branch without an upstream and for a detached HEAD.
public record UpstreamCounts(int AheadBy, int BehindBy);

public record RepositoryStatus(UpstreamCounts Upstream, IReadOnlyList<FileChange> Changes)
{
    public int ConflictCount => Changes.Count(change => change.Conflict is not null);
}
