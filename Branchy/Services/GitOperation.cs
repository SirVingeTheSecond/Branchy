using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// A git command that changes a repository.
/// Every such command of Branchy is created here.
/// This is the one place that states what each command changes and what it waits for.
/// <see cref="Repository.RunAsync"/> runs it and reads those areas again afterwards.
/// </summary>
public class GitOperation
{
    private const string StashKeptAfterConflict = "The stash is kept. Drop it once the conflicts are resolved.";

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
    public RepositoryArea Changes { get; }

    /// <summary>
    /// The locks the command waits for and keeps until it and its reads have finished.
    /// </summary>
    public RepositoryLocks Locks { get; }

    /// <summary>
    /// Runs the command in the repository at the given path and passes each step git reports on.
    /// Only a remote command stops on the cancellation.
    /// A local write runs to its end so that it never leaves the index half written.
    /// </summary>
    public Func<IGitService, string, Action<GitProgress>, CancellationToken, Task> Run { get; }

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

    // The side's version is checked out and staged.
    // A side without a version of the file deleted it and "git rm" records that deletion.
    // SourceGit resolves a conflict the same way.
    public static GitOperation TakeSide(FileChange change, ConflictSide side)
    {
        var conflict = change.Conflict ?? throw new ArgumentException($"{change.Path} has no conflict.", nameof(change));
        return IndexWrite(side == ConflictSide.Ours ? "Taking ours" : "Taking theirs", RepositoryArea.Status, async (git, path) =>
        {
            if (ConflictSides.Of(conflict).Has(side))
            {
                await git.CheckoutSideAsync(path, change.Path, side);
                await git.StageAsync(path, change.Path);
            }
            else
            {
                await git.RemoveAsync(path, change.Path);
            }
        });
    }

    // Git stages the file after the tool exits.
    // The index lock therefore stays taken for as long as the tool is open.
    public static GitOperation ResolveInMergeTool(FileChange change) =>
        IndexWrite("Resolving in merge tool", RepositoryArea.Status, (git, path) => git.RunMergeToolAsync(path, change.Path));

    public static GitOperation StageLines(FileChange change, string shownDiff, LineSelection selection) =>
        LineWrite(
            "Staging lines",
            new LineChange(change, shownDiff, selection),
            new LinePatch(PatchBuilder.ForStage, (git, path, patch) => git.StagePatchAsync(path, patch), Stage(change)));

    public static GitOperation UnstageLines(FileChange change, string shownDiff, LineSelection selection) =>
        LineWrite(
            "Unstaging lines",
            new LineChange(change, shownDiff, selection),
            new LinePatch(PatchBuilder.ForReverse, (git, path, patch) => git.UnstagePatchAsync(path, patch), Unstage(change)));

    public static GitOperation DiscardLines(FileChange change, string shownDiff, LineSelection selection) =>
        LineWrite(
            "Discarding lines",
            new LineChange(change, shownDiff, selection),
            new LinePatch(PatchBuilder.ForReverse, (git, path, patch) => git.DiscardPatchAsync(path, patch), Discard(change)));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        IndexWrite("Committing", RepositoryArea.All, (git, path) => git.CommitAsync(path, message));

    public static GitOperation Switch(string localBranchName) =>
        IndexWrite("Switching branch", RepositoryArea.All, (git, path) => git.SwitchAsync(path, localBranchName));

    public static GitOperation CreateBranch(string localBranchName, string startPoint) =>
        IndexWrite("Creating branch", RepositoryArea.Branches, (git, path) => git.CreateBranchAsync(path, localBranchName, startPoint));

    public static GitOperation SwitchToNewBranch(string localBranchName, string startPoint) =>
        IndexWrite("Creating branch", RepositoryArea.All, (git, path) => git.SwitchToNewBranchAsync(path, localBranchName, startPoint));

    // A rename of the current branch changes the branch name HEAD shows.
    public static GitOperation RenameBranch(string localBranchName, string newLocalBranchName) =>
        IndexWrite(
            "Renaming branch",
            RepositoryArea.Branches | RepositoryArea.Head,
            (git, path) => git.RenameBranchAsync(path, localBranchName, newLocalBranchName));

    public static GitOperation DeleteBranch(string localBranchName) =>
        IndexWrite("Deleting branch", RepositoryArea.Branches, (git, path) => git.DeleteBranchAsync(path, localBranchName));

    public static GitOperation ForceDeleteBranch(string localBranchName) =>
        IndexWrite("Deleting branch", RepositoryArea.Branches, (git, path) => git.ForceDeleteBranchAsync(path, localBranchName));

    public static GitOperation Merge(string branchName) =>
        IndexWrite("Merging", RepositoryArea.All, (git, path) => git.MergeAsync(path, branchName));

    public static GitOperation Abort(OperationInProgress operation) =>
        IndexWrite("Aborting", RepositoryArea.All, (git, path) => git.AbortAsync(path, operation));

    // A merge is concluded by Commit instead.
    public static GitOperation Continue(OperationInProgress operation) =>
        IndexWrite("Continuing", RepositoryArea.All, (git, path) => git.ContinueAsync(path, operation));

    public static GitOperation Stash(StashRequest request) =>
        IndexWrite("Stashing", RepositoryArea.Status | RepositoryArea.Stashes, (git, path) => git.StashAsync(path, request));

    // Apply leaves the list as it is.
    // It still reads the list so that a refusal of StashWrite shows the list as it is now.
    public static GitOperation ApplyStash(StashEntry stash) =>
        StashWrite("Applying stash", RepositoryArea.Status | RepositoryArea.Stashes, stash, (git, path) => git.ApplyStashAsync(path, stash.Index));

    // Git keeps the stash after a pop that stops on a conflict.
    // The pop starts no operation in progress and Repository therefore throws its failure.
    public static GitOperation PopStash(StashEntry stash) =>
        StashWrite("Popping stash", RepositoryArea.Status | RepositoryArea.Stashes, stash, async (git, path) =>
        {
            try
            {
                await git.PopStashAsync(path, stash.Index);
            }
            catch (GitException exception) when (exception.Kind == GitErrorKind.Conflict)
            {
                throw new InvalidOperationException($"{exception.Message}\n{StashKeptAfterConflict}", exception);
            }
        });

    public static GitOperation DropStash(StashEntry stash) =>
        StashWrite("Dropping stash", RepositoryArea.Stashes, stash, (git, path) => git.DropStashAsync(path, stash.Index));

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

    // A fetch moves only the remote branches and the counts of commits ahead and behind.
    public static GitOperation Fetch { get; } =
        new(
            "Fetching",
            RepositoryArea.Status | RepositoryArea.Branches,
            RepositoryLocks.Remote,
            (git, path, onProgress, cancellationToken) => git.FetchAsync(path, onProgress, cancellationToken));

    public static GitOperation DeleteRemoteBranch(string remoteName, string localBranchName) =>
        new(
            "Deleting remote branch",
            RepositoryArea.Status | RepositoryArea.Branches,
            RepositoryLocks.Remote,
            (git, path, onProgress, cancellationToken) => git.DeleteRemoteBranchAsync(path, remoteName, localBranchName, onProgress, cancellationToken));

    // A refresh saves file times first and then reads every area.
    public static GitOperation RefreshIndex { get; } =
        IndexWrite("Refreshing", RepositoryArea.All, RefreshIndexUnlessLockedAsync);

    // A local write waits only for the index lock and runs to its end without a cancellation.
    private static GitOperation IndexWrite(string name, RepositoryArea changes, Func<IGitService, string, Task> run) =>
        new(name, changes, RepositoryLocks.Index, (git, path, _, _) => run(git, path));

    // A stash made in a terminal after the last read moves every older stash down a row.
    // Its stash@{N} would then name another stash and a drop would delete the wrong one.
    // The list is read again under the index lock and the stash has to be at its row still.
    // "rev-parse --verify --quiet stash@{N}" would exit with 128 and no message for a row past the end of the list.
    private static GitOperation StashWrite(string name, RepositoryArea changes, StashEntry stash, Func<IGitService, string, Task> run) =>
        IndexWrite(name, changes, async (git, path) =>
        {
            var stashes = await git.GetStashesAsync(path, CancellationToken.None);
            if (stashes.ElementAtOrDefault(stash.Index)?.Id != stash.Id)
            {
                throw new InvalidOperationException("The stash list changed. Select the stash again.");
            }

            await run(git, path);
        });

    // The diff is read again under the index lock and compared with the text the user selected the lines on.
    // A changed text would make the selection point at other lines.
    // lazygit avoids the same problem by reading the diff again on every key.
    // A selection of every changed line runs the operation on the whole file, as lazygit does.
    // An added, deleted or mode-changed file then keeps its real state.
    private static GitOperation LineWrite(string name, LineChange lines, LinePatch patch) =>
        IndexWrite(name, RepositoryArea.Status, async (git, path) =>
        {
            var current = await ReadDiffAsync(git, path, lines.Change, CancellationToken.None);
            if (current.Text != lines.ShownDiff)
            {
                throw new InvalidOperationException($"The diff of {lines.Change.Path} changed after it was shown. Select the lines again.");
            }

            var diff = DiffParser.Parse(lines.ShownDiff).Single();
            if (lines.Selection.CoversEveryChangedLineOf(diff))
            {
                await patch.WholeFile.Run(git, path, _ => { }, CancellationToken.None);
                return;
            }

            await patch.Apply(git, path, patch.Build(lines.Change.Path, diff, lines.Selection));
        });

    // An untracked file is shown as a new file.
    public static Task<DiffRead> ReadDiffAsync(IGitService git, string repositoryPath, FileChange change, CancellationToken cancellationToken)
    {
        if (change.IsStaged)
        {
            return git.GetStagedDiffAsync(repositoryPath, change.Path, cancellationToken);
        }

        return change.Kind == FileChangeKind.Untracked
            ? git.GetUntrackedDiffAsync(repositoryPath, change.Path, cancellationToken)
            : git.GetUnstagedDiffAsync(repositoryPath, change.Path, cancellationToken);
    }

    // Saving file times only makes later reads faster.
    // When another git keeps the index locked the reads go ahead without it.
    public static async Task RefreshIndexUnlessLockedAsync(IGitService git, string path)
    {
        try
        {
            await git.RefreshIndexAsync(path);
        }
        catch (GitException exception) when (exception.Kind == GitErrorKind.IndexLocked)
        {
        }
    }

    /// <param name="ShownDiff">The diff text the user selected the lines on.</param>
    private record LineChange(FileChange Change, string ShownDiff, LineSelection Selection);

    /// <param name="Build">Builds the patch from the path, the diff and the selection.</param>
    /// <param name="Apply">Applies the patch in the repository at the path.</param>
    /// <param name="WholeFile">The operation on the whole file that a selection of every changed line runs.</param>
    private record LinePatch(
        Func<string, FileDiff, LineSelection, string> Build,
        Func<IGitService, string, string, Task> Apply,
        GitOperation WholeFile);
}
