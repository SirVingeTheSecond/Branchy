namespace Branchy.Services;

/// <summary>
/// The locks of a repository that Branchy's own git commands wait for.
/// Git protects each file it writes with a lock file.
/// It fails when another git has created that lock file first.
/// These locks make Branchy's commands wait for each other instead.
/// </summary>
[Flags]
public enum RepositoryLocks
{
    /// <summary>
    /// The index and the working tree.
    /// </summary>
    Index = 1,

    /// <summary>
    /// The remote branches.
    /// Pull, push and fetch all update them.
    /// </summary>
    Remote = 2
}
