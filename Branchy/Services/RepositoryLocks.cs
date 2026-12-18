namespace Branchy.Services;

// Git fails when another git has created the lock file of a file it writes.
// These locks make Branchy's own commands wait for each other instead.
[Flags]
public enum RepositoryLocks
{
    // The index and the working tree.
    Index = 1,
    Remote = 2
}
