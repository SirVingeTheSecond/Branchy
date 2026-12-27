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
public record FileChange(string Path, FileChangeKind Kind, bool IsStaged, string? OriginalPath = null, ConflictKind? Conflict = null)
{
    // Git lists every untracked file by its own path.
    // It lists a folder only when the folder is another repository or a linked worktree.
    public bool IsNestedWorkingTree => Kind == FileChangeKind.Untracked && Path.EndsWith(GitPath.Separator);
}
