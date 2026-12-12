using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// A git command that changes a repository, together with the areas it changes.
/// Every such command of Branchy is created here.
/// This is the one place that states what each command changes.
/// <see cref="Repository.RunAsync"/> runs it and reads those areas again afterwards.
/// </summary>
public sealed class GitOperation
{
    private GitOperation(RepositoryArea changes, Func<IGitService, string, Task> run)
    {
        Changes = changes;
        Run = run;
    }

    /// <summary>
    /// The areas that are read again after the command.
    /// </summary>
    internal RepositoryArea Changes { get; }

    /// <summary>
    /// Runs the command in the repository at the given path.
    /// </summary>
    internal Func<IGitService, string, Task> Run { get; }

    public static GitOperation Stage(FileChange change) =>
        new(RepositoryArea.Status, (git, path) => git.StageAsync(path, change.Path));

    // A staged rename is unstaged from both of its paths.
    // Unstaging only the new path would leave the deletion of the old one staged.
    public static GitOperation Unstage(FileChange change) =>
        new(RepositoryArea.Status, (git, path) => git.UnstageAsync(
            path, change.OriginalPath is null ? [change.Path] : [change.Path, change.OriginalPath]));

    public static GitOperation StageAll { get; } = new(RepositoryArea.Status, (git, path) => git.StageAllAsync(path));

    public static GitOperation UnstageAll { get; } = new(RepositoryArea.Status, (git, path) => git.UnstageAllAsync(path));

    public static GitOperation Discard(FileChange change) =>
        new(RepositoryArea.Status, (git, path) => change.Kind == FileChangeKind.Untracked
            ? git.DeleteUntrackedAsync(path, change.Path)
            : git.RestoreAsync(path, change.Path));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        new(RepositoryArea.All, (git, path) => git.CommitAsync(path, message));

    public static GitOperation Switch(string localBranchName) =>
        new(RepositoryArea.All, (git, path) => git.SwitchAsync(path, localBranchName));

    // Pull and push move the remote branches as well.
    public static GitOperation Pull { get; } = new(RepositoryArea.All, (git, path) => git.PullAsync(path));

    public static GitOperation Push { get; } = new(RepositoryArea.All, (git, path) => git.PushAsync(path));

    // A refresh saves file times first and then reads every area.
    internal static GitOperation RefreshIndex { get; } = new(RepositoryArea.All, RefreshIndexUnlessLockedAsync);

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
