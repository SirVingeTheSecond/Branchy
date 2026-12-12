namespace Branchy.Services;

[Flags]
public enum RepositoryAreas
{
    Status = 1,
    Branches = 2,
    All = Status | Branches
}

public static class AreasChangedBy
{
    public const RepositoryAreas Stage = RepositoryAreas.Status;
    public const RepositoryAreas Unstage = RepositoryAreas.Status;
    public const RepositoryAreas StageAll = RepositoryAreas.Status;
    public const RepositoryAreas UnstageAll = RepositoryAreas.Status;
    public const RepositoryAreas Discard = RepositoryAreas.Status;

    // The first commit of a repository creates its branch.
    public const RepositoryAreas Commit = RepositoryAreas.All;

    public const RepositoryAreas Switch = RepositoryAreas.All;

    // Saving file times changes nothing Branchy shows.
    // It runs as part of a refresh.
    // A refresh reads every area.
    public const RepositoryAreas RefreshIndex = RepositoryAreas.All;

    // Pull and push move the remote branches as well.
    public const RepositoryAreas Pull = RepositoryAreas.All;
    public const RepositoryAreas Push = RepositoryAreas.All;
}
