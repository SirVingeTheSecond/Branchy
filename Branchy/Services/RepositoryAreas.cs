namespace Branchy.Services;

[Flags]
public enum RepositoryAreas
{
    Status = 1,
    Branches = 2,
    Head = 4,
    Stashes = 8,
    All = Status | Branches | Head | Stashes
}
