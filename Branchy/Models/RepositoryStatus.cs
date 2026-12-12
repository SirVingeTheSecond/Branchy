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
/// A file changed in the index (<see cref="IsStaged"/>) or in the working tree.
/// </summary>
/// <param name="OriginalPath">The path before a rename or copy.
/// Both the staged and the unstaged change of a renamed file have it.
/// It is null for any other change.</param>
public sealed record FileChange(string Path, FileChangeKind Kind, bool IsStaged, string? OriginalPath = null);

/// <param name="Name">The current branch, or "(detached)" when HEAD points at a commit.</param>
public sealed record BranchStatus(string Name, int AheadBy, int BehindBy);

public sealed record RepositoryStatus(BranchStatus Branch, IReadOnlyList<FileChange> Changes);
