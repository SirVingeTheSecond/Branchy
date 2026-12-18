namespace Branchy.Models;

public record StashEntry(int Index, string Id, IReadOnlyList<string> ParentIds, DateTimeOffset CreatedAt, string Message)
{
    // The stash commit's first parent is HEAD at stash time and its files against it are the tracked changes.
    // A third parent is a root commit of the untracked files (git-stash docs).
    public IReadOnlyList<CommitComparison> FileComparisons =>
        ParentIds is [var headId, _, var untrackedId] ? [new(headId, Id), new(null, untrackedId)] : [new(ParentIds[0], Id)];
}
