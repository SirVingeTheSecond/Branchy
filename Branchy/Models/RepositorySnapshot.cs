namespace Branchy.Models;

/// <summary>
/// The status and the branches of a repository.
/// Each is read again after a command that changes it and after a change made outside Branchy.
/// </summary>
public sealed record RepositorySnapshot(RepositoryStatus Status, IReadOnlyList<Branch> Branches);
