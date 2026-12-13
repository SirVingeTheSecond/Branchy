namespace Branchy.Models;

/// <summary>
/// The status, the branches, the head and the stashes of a repository.
/// Each is read again after a command that changes it and after a change made outside Branchy.
/// </summary>
/// <param name="Stashes">The stashes, newest first.</param>
public sealed record RepositorySnapshot(RepositoryStatus Status, IReadOnlyList<Branch> Branches, RepositoryHead Head, IReadOnlyList<StashEntry> Stashes);
