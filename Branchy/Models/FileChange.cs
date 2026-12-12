namespace Branchy.Models;

public enum FileChangeKind
{
    Modified,
    Added,
    Deleted,
    Renamed,
    Untracked
}

public record FileChange(string Path, FileChangeKind Kind, bool IsStaged, string? OriginalPath = null);
