using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// A git command that changes a repository.
/// Every such command of Branchy is created here.
/// This is the one place that states what each command changes and what it waits for.
/// <see cref="Repository.RunAsync"/> runs it and reads those areas again afterwards.
/// </summary>
public sealed class GitOperation
{
    private GitOperation(RepositoryArea changes, RepositoryLocks locks, Func<IGitService, string, Task> run)
    {
        Changes = changes;
        Locks = locks;
        Run = run;
    }

    /// <summary>
    /// The areas that are read again after the command.
    /// </summary>
    internal RepositoryArea Changes { get; }

    /// <summary>
    /// The locks the command waits for and keeps until it and its reads have finished.
    /// </summary>
    internal RepositoryLocks Locks { get; }

    /// <summary>
    /// Runs the command in the repository at the given path.
    /// </summary>
    internal Func<IGitService, string, Task> Run { get; }

    public static GitOperation Stage(FileChange change) =>
        new(RepositoryArea.Status, RepositoryLocks.Index, (git, path) => git.StageAsync(path, change.Path));

    // A staged rename is unstaged from both of its paths.
    // Unstaging only the new path would leave the deletion of the old one staged.
    public static GitOperation Unstage(FileChange change) =>
        new(RepositoryArea.Status, RepositoryLocks.Index, (git, path) => git.UnstageAsync(
            path, change.OriginalPath is null ? [change.Path] : [change.Path, change.OriginalPath]));

    public static GitOperation StageAll { get; } = new(RepositoryArea.Status, RepositoryLocks.Index, (git, path) => git.StageAllAsync(path));

    public static GitOperation UnstageAll { get; } = new(RepositoryArea.Status, RepositoryLocks.Index, (git, path) => git.UnstageAllAsync(path));

    public static GitOperation Discard(FileChange change) =>
        new(RepositoryArea.Status, RepositoryLocks.Index, (git, path) => change.Kind == FileChangeKind.Untracked
            ? git.DeleteUntrackedAsync(path, change.Path)
            : git.RestoreAsync(path, change.Path));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        new(RepositoryArea.All, RepositoryLocks.Index, (git, path) => git.CommitAsync(path, message));

    public static GitOperation Switch(string localBranchName) =>
        new(RepositoryArea.All, RepositoryLocks.Index, (git, path) => git.SwitchAsync(path, localBranchName));

    // Pull and push move the remote branches as well.
    // A pull merges into the working tree and the index.
    public static GitOperation Pull { get; } =
        new(RepositoryArea.All, RepositoryLocks.Remote | RepositoryLocks.Index, (git, path) => git.PullAsync(path));

    // A push leaves the index alone.
    // Staging and committing therefore go ahead while it waits for the network.
    public static GitOperation Push { get; } = new(RepositoryArea.All, RepositoryLocks.Remote, (git, path) => git.PushAsync(path));

    // A refresh saves file times first and then reads every area.
    internal static GitOperation RefreshIndex { get; } = new(RepositoryArea.All, RepositoryLocks.Index, RefreshIndexUnlessLockedAsync);

    // Saving file times only makes later reads faster.
    // When another git keeps the index locked the reads go ahead without it.
    internal static async Task RefreshIndexUnlessLockedAsync(IGitService git, string path)
    {
        try
        {
            await git.RefreshIndexAsync(path);
        }
        catch (GitException exception) when (exception.Kind == GitErrorKind.IndexLocked)
        {
        }
    }
}
