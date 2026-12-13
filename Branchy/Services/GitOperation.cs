using Branchy.Models;

namespace Branchy.Services;

// Every git command of Branchy that changes a repository is created here with the areas it changes and the locks it waits for.
public class GitOperation
{
    private GitOperation(string name, RepositoryAreas changedAreas, RepositoryLocks locks, Func<IGitService, RepositoryLocation, Action<GitProgress>, CancellationToken, Task> run)
    {
        Name = name;
        ChangedAreas = changedAreas;
        Locks = locks;
        Run = run;
    }

    public string Name { get; }

    public RepositoryAreas ChangedAreas { get; }

    public RepositoryLocks Locks { get; }

    // Only a remote command stops on the cancellation.
    // A local write runs to its end so that it never leaves the index half written.
    public Func<IGitService, RepositoryLocation, Action<GitProgress>, CancellationToken, Task> Run { get; }

    public static GitOperation Stage(FileChange change) =>
        IndexWrite("Staging", RepositoryAreas.Status, (git, location) => git.StageAsync(location.WorkingTree, change.Path));

    // A staged rename is unstaged from both of its paths.
    // Unstaging only the new path would leave the deletion of the old one staged.
    public static GitOperation Unstage(FileChange change) =>
        IndexWrite("Unstaging", RepositoryAreas.Status, (git, location) => git.UnstageAsync(
            location.WorkingTree, change.OriginalPath is null ? [change.Path] : [change.Path, change.OriginalPath]));

    public static GitOperation StageAll { get; } =
        IndexWrite("Staging all", RepositoryAreas.Status, (git, location) => git.StageAllAsync(location.WorkingTree));

    // "git reset" without paths also ends a merge, cherry-pick or revert that stopped on a conflict.
    public static GitOperation UnstageAll { get; } =
        IndexWrite("Unstaging all", RepositoryAreas.Status | RepositoryAreas.Head, (git, location) => git.UnstageAllAsync(location.WorkingTree));

    public static GitOperation Discard(FileChange change) =>
        IndexWrite("Discarding", RepositoryAreas.Status, (git, location) => change.Kind == FileChangeKind.Untracked
            ? git.DeleteUntrackedAsync(location.WorkingTree, change.Path)
            : git.RestoreAsync(location.WorkingTree, change.Path));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        IndexWrite("Committing", RepositoryAreas.All, (git, location) => git.CommitAsync(location.WorkingTree, message));

    public static GitOperation Switch(string localBranchName) =>
        IndexWrite("Switching branch", RepositoryAreas.All, (git, location) => git.SwitchAsync(location.WorkingTree, localBranchName));

    // Pull and push move the remote branches as well.
    // A pull merges into the working tree and the index.
    public static GitOperation Pull { get; } =
        new(
            "Pulling",
            RepositoryAreas.All,
            RepositoryLocks.Remote | RepositoryLocks.Index,
            (git, location, onProgress, cancellationToken) => git.PullAsync(location.WorkingTree, onProgress, cancellationToken));

    // A push leaves the index and HEAD alone.
    // Staging and committing therefore go ahead while it waits for the network.
    public static GitOperation Push { get; } =
        new(
            "Pushing",
            RepositoryAreas.Status | RepositoryAreas.Branches,
            RepositoryLocks.Remote,
            (git, location, onProgress, cancellationToken) => git.PushAsync(location.WorkingTree, onProgress, cancellationToken));

    public static GitOperation RefreshIndex { get; } =
        IndexWrite("Refreshing", RepositoryAreas.All, (git, location) => RefreshIndexUnlessLockedAsync(git, location.WorkingTree));

    private static GitOperation IndexWrite(string name, RepositoryAreas changedAreas, Func<IGitService, RepositoryLocation, Task> run) =>
        new(name, changedAreas, RepositoryLocks.Index, (git, location, _, _) => run(git, location));

    public static Task<DiffOutput> GetWorkingTreeDiffAsync(IGitService git, RepositoryLocation location, FileChange change, CancellationToken cancellationToken)
    {
        if (change.IsStaged)
        {
            return git.GetStagedDiffAsync(location, change.Path, cancellationToken);
        }

        return change.Kind == FileChangeKind.Untracked
            ? git.GetUntrackedDiffAsync(location, change.Path, cancellationToken)
            : git.GetUnstagedDiffAsync(location, change.Path, cancellationToken);
    }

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
