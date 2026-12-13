namespace Branchy.Models;

public enum FileChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Untracked,
    Conflicted
}

/// <summary>
/// What each side did to a conflicted file, from the XY field of an unmerged entry of git status.
/// "Us" is the side of HEAD and "them" the side git brings in.
/// </summary>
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

/// <summary>
/// A file changed in the index (<see cref="IsStaged"/>) or in the working tree.
/// </summary>
/// <param name="OriginalPath">The path before a rename or copy.
/// Both the staged and the unstaged change of a renamed file have it.
/// It is null for any other change.</param>
/// <param name="Conflict">What each side did to a file whose <paramref name="Kind"/> is <see cref="FileChangeKind.Conflicted"/>.
/// It is null for any other change.</param>
public sealed record FileChange(string Path, FileChangeKind Kind, bool IsStaged, string? OriginalPath = null, ConflictKind? Conflict = null);

/// <summary>
/// How many commits the current branch is ahead of and behind its upstream.
/// Both are 0 for a branch without an upstream and for a detached HEAD.
/// </summary>
public sealed record UpstreamCounts(int AheadBy, int BehindBy);

public sealed record RepositoryStatus(UpstreamCounts Upstream, IReadOnlyList<FileChange> Changes)
{
    public int ConflictCount => Changes.Count(change => change.Conflict is not null);
}
