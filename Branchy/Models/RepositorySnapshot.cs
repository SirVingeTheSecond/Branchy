namespace Branchy.Models;

public record RepositorySnapshot(RepositoryStatus Status, IReadOnlyList<Branch> Branches, RepositoryHead Head, IReadOnlyList<StashEntry> Stashes);
