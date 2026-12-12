using Branchy.Models;

namespace Branchy.Services;

// Every git command of Branchy that changes a repository is created here with the areas it changes.
public class GitOperation
{
    private GitOperation(RepositoryAreas changedAreas, Func<IGitService, RepositoryLocation, Task> run)
    {
        ChangedAreas = changedAreas;
        Run = run;
    }

    public RepositoryAreas ChangedAreas { get; }

    public Func<IGitService, RepositoryLocation, Task> Run { get; }

    public static GitOperation Stage(FileChange change) =>
        new(RepositoryAreas.Status, (git, location) => git.StageAsync(location.WorkingTree, change.Path));

    // A staged rename is unstaged from both of its paths.
    // Unstaging only the new path would leave the deletion of the old one staged.
    public static GitOperation Unstage(FileChange change) =>
        new(RepositoryAreas.Status, (git, location) => git.UnstageAsync(
            location.WorkingTree, change.OriginalPath is null ? [change.Path] : [change.Path, change.OriginalPath]));

    public static GitOperation StageAll { get; } = new(RepositoryAreas.Status, (git, location) => git.StageAllAsync(location.WorkingTree));

    public static GitOperation UnstageAll { get; } = new(RepositoryAreas.Status, (git, location) => git.UnstageAllAsync(location.WorkingTree));

    public static GitOperation Discard(FileChange change) =>
        new(RepositoryAreas.Status, (git, location) => change.Kind == FileChangeKind.Untracked
            ? git.DeleteUntrackedAsync(location.WorkingTree, change.Path)
            : git.RestoreAsync(location.WorkingTree, change.Path));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        new(RepositoryAreas.All, (git, location) => git.CommitAsync(location.WorkingTree, message));

    public static GitOperation Switch(string localBranchName) =>
        new(RepositoryAreas.All, (git, location) => git.SwitchAsync(location.WorkingTree, localBranchName));

    // Pull and push move the remote branches as well.
    public static GitOperation Pull { get; } = new(RepositoryAreas.All, (git, location) => git.PullAsync(location.WorkingTree));

    public static GitOperation Push { get; } = new(RepositoryAreas.All, (git, location) => git.PushAsync(location.WorkingTree));

    public static GitOperation RefreshIndex { get; } = new(RepositoryAreas.All, (git, location) => RefreshIndexUnlessLockedAsync(git, location.WorkingTree));

    // Saving file times only makes later reads faster.
    // When another git keeps the index locked the reads go ahead without it.
    public static async Task RefreshIndexUnlessLockedAsync(IGitService git, string workingTree)
    {
        try
        {
            await git.RefreshIndexAsync(workingTree);
        }
        catch (GitException exception) when (exception.Kind == GitErrorKind.IndexLocked)
        {
        }
    }
}
