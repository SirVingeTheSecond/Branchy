namespace Branchy.Models;

// Both are 0 for a branch without an upstream and for a detached HEAD.
public record UpstreamCounts(int AheadBy, int BehindBy);

public record RepositoryStatus(UpstreamCounts Upstream, IReadOnlyList<FileChange> Changes)
{
    public int ConflictCount => Changes.Count(change => change.Conflict is not null);
}
