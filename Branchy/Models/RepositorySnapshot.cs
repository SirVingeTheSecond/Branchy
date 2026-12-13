namespace Branchy.Models;

/// <summary>
/// The status, the branches and the head of a repository.
/// Each is read again after a command that changes it and after a change made outside Branchy.
/// </summary>
public sealed record RepositorySnapshot(RepositoryStatus Status, IReadOnlyList<Branch> Branches, RepositoryHead Head);
