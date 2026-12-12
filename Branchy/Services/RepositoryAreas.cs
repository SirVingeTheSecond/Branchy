namespace Branchy.Services;

[Flags]
public enum RepositoryAreas
{
    Status = 1,
    Branches = 2,
    All = Status | Branches
}

