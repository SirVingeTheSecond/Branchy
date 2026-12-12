namespace Branchy.Models;

/// <summary>
/// The status and the branches of a repository.
/// No git command runs between the two reads.
/// </summary>
public sealed record RepositorySnapshot(RepositoryStatus Status, IReadOnlyList<Branch> Branches);
