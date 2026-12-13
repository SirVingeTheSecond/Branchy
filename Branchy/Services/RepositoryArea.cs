namespace Branchy.Services;

/// <summary>
/// The parts of a repository that Branchy reads separately.
/// </summary>
[Flags]
public enum RepositoryArea
{
    Status = 1,
    Branches = 2,
    Head = 4,
    Stashes = 8,
    All = Status | Branches | Head | Stashes
}
