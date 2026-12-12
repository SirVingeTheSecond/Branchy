namespace Branchy.Services;

/// <summary>
/// The parts of a repository that Branchy reads separately.
/// </summary>
[Flags]
public enum RepositoryArea
{
    Status = 1,
    Branches = 2,
    All = Status | Branches
}

/// <summary>
/// The areas each git command of Branchy changes.
/// Only those areas are read again after the command.
/// This is the one place that states what each command changes.
/// </summary>
public static class AreasChangedBy
{
    public const RepositoryArea Stage = RepositoryArea.Status;
    public const RepositoryArea Unstage = RepositoryArea.Status;
    public const RepositoryArea StageAll = RepositoryArea.Status;
    public const RepositoryArea UnstageAll = RepositoryArea.Status;
    public const RepositoryArea Discard = RepositoryArea.Status;

    // The first commit of a repository creates its branch.
    public const RepositoryArea Commit = RepositoryArea.All;

    public const RepositoryArea Switch = RepositoryArea.All;

    // Saving file times changes nothing Branchy shows.
    // It runs as part of a refresh.
    // A refresh reads every area.
    public const RepositoryArea RefreshIndex = RepositoryArea.All;

    // Pull and push move the remote branches as well.
    public const RepositoryArea Pull = RepositoryArea.All;
    public const RepositoryArea Push = RepositoryArea.All;
}
