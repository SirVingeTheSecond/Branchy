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

public record FileChange(string Path, FileChangeKind Kind, bool IsStaged, string? OriginalPath = null, ConflictKind? Conflict = null);
