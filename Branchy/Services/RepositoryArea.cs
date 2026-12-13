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
    All = Status | Branches | Head
}
