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
    private GitOperation(string name, RepositoryArea changes, RepositoryLocks locks, Func<IGitService, string, Action<GitProgress>, CancellationToken, Task> run)
    {
        Name = name;
        Changes = changes;
        Locks = locks;
        Run = run;
    }

    /// <summary>
    /// What the operation does, such as "Pushing", for the status bar.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The areas that are read again after the command.
    /// </summary>
    internal RepositoryArea Changes { get; }

    /// <summary>
    /// The locks the command waits for and keeps until it and its reads have finished.
    /// </summary>
    internal RepositoryLocks Locks { get; }

    /// <summary>
    /// Runs the command in the repository at the given path and passes each step git reports on.
    /// Only a remote command stops on the cancellation.
    /// A local write runs to its end so that it never leaves the index half written.
    /// </summary>
    internal Func<IGitService, string, Action<GitProgress>, CancellationToken, Task> Run { get; }

    public static GitOperation Stage(FileChange change) =>
        IndexWrite("Staging", RepositoryArea.Status, (git, path) => git.StageAsync(path, change.Path));

    // A staged rename is unstaged from both of its paths.
    // Unstaging only the new path would leave the deletion of the old one staged.
    public static GitOperation Unstage(FileChange change) =>
        IndexWrite("Unstaging", RepositoryArea.Status, (git, path) => git.UnstageAsync(
            path, change.OriginalPath is null ? [change.Path] : [change.Path, change.OriginalPath]));

    public static GitOperation StageAll { get; } =
        IndexWrite("Staging all", RepositoryArea.Status, (git, path) => git.StageAllAsync(path));

    // "git reset" without paths also ends a merge, cherry-pick or revert that stopped on a conflict.
    public static GitOperation UnstageAll { get; } =
        IndexWrite("Unstaging all", RepositoryArea.Status | RepositoryArea.Head, (git, path) => git.UnstageAllAsync(path));

    public static GitOperation Discard(FileChange change) =>
        IndexWrite("Discarding", RepositoryArea.Status, (git, path) => change.Kind == FileChangeKind.Untracked
            ? git.DeleteUntrackedAsync(path, change.Path)
            : git.RestoreAsync(path, change.Path));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        IndexWrite("Committing", RepositoryArea.All, (git, path) => git.CommitAsync(path, message));

    public static GitOperation Switch(string localBranchName) =>
        IndexWrite("Switching branch", RepositoryArea.All, (git, path) => git.SwitchAsync(path, localBranchName));

    // Pull and push move the remote branches as well.
    // A pull merges into the working tree and the index.
    public static GitOperation Pull { get; } =
        new(
            "Pulling",
            RepositoryArea.All,
            RepositoryLocks.Remote | RepositoryLocks.Index,
            (git, path, onProgress, cancellationToken) => git.PullAsync(path, onProgress, cancellationToken));

    // A push leaves the index and HEAD alone.
    // Staging and committing therefore go ahead while it waits for the network.
    public static GitOperation Push { get; } =
        new(
            "Pushing",
            RepositoryArea.Status | RepositoryArea.Branches,
            RepositoryLocks.Remote,
            (git, path, onProgress, cancellationToken) => git.PushAsync(path, onProgress, cancellationToken));

    // A refresh saves file times first and then reads every area.
    internal static GitOperation RefreshIndex { get; } =
        IndexWrite("Refreshing", RepositoryArea.All, RefreshIndexUnlessLockedAsync);

    // A local write waits only for the index lock and runs to its end without a cancellation.
    private static GitOperation IndexWrite(string name, RepositoryArea changes, Func<IGitService, string, Task> run) =>
        new(name, changes, RepositoryLocks.Index, (git, path, _, _) => run(git, path));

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
