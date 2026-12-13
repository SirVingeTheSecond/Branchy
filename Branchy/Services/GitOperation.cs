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

    // A side without a version of the file deleted it and "git rm" records that deletion.
    // SourceGit resolves a conflict the same way.
    public static GitOperation TakeSide(FileChange change, ConflictSide side)
    {
        var conflict = change.Conflict ?? throw new ArgumentException($"{change.Path} has no conflict.", nameof(change));
        return IndexWrite(side == ConflictSide.Ours ? "Taking ours" : "Taking theirs", RepositoryAreas.Status, async (git, location) =>
        {
            if (ConflictSides.Of(conflict).Has(side))
            {
                await git.CheckoutSideAsync(location.WorkingTree, change.Path, side);
                await git.StageAsync(location.WorkingTree, change.Path);
            }
            else
            {
                await git.RemoveAsync(location.WorkingTree, change.Path);
            }
        });
    }

    // Git stages the file after the tool exits.
    // The index lock therefore stays taken for as long as the tool is open.
    public static GitOperation ResolveInMergeTool(FileChange change) =>
        IndexWrite("Resolving in merge tool", RepositoryAreas.Status, (git, location) => git.RunMergeToolAsync(location.WorkingTree, change.Path));

    public static GitOperation StageLines(FileChange change, string shownDiff, LineSelection selection) =>
        LineWrite(
            "Staging lines",
            new ShownLineSelection(change, shownDiff, selection),
            new LinePatch(PatchBuilder.Forward, (git, workingTree, patch) => git.StagePatchAsync(workingTree, patch), Stage(change)));

    public static GitOperation UnstageLines(FileChange change, string shownDiff, LineSelection selection) =>
        LineWrite(
            "Unstaging lines",
            new ShownLineSelection(change, shownDiff, selection),
            new LinePatch(PatchBuilder.Reverse, (git, workingTree, patch) => git.UnstagePatchAsync(workingTree, patch), Unstage(change)));

    public static GitOperation DiscardLines(FileChange change, string shownDiff, LineSelection selection) =>
        LineWrite(
            "Discarding lines",
            new ShownLineSelection(change, shownDiff, selection),
            new LinePatch(PatchBuilder.Reverse, (git, workingTree, patch) => git.DiscardPatchAsync(workingTree, patch), Discard(change)));

    // The first commit of a repository creates its branch.
    public static GitOperation Commit(string message) =>
        IndexWrite("Committing", RepositoryAreas.All, (git, location) => git.CommitAsync(location.WorkingTree, message));

    public static GitOperation Switch(string localBranchName) =>
        IndexWrite("Switching branch", RepositoryAreas.All, (git, location) => git.SwitchAsync(location.WorkingTree, localBranchName));

    public static GitOperation CreateBranch(string localBranchName, string startPoint) =>
        IndexWrite("Creating branch", RepositoryAreas.Branches, (git, location) => git.CreateBranchAsync(location.WorkingTree, localBranchName, startPoint));

    public static GitOperation SwitchToNewBranch(string localBranchName, string startPoint) =>
        IndexWrite("Creating branch", RepositoryAreas.All, (git, location) => git.SwitchToNewBranchAsync(location.WorkingTree, localBranchName, startPoint));

    // A rename of the current branch changes the branch name HEAD shows.
    public static GitOperation RenameBranch(string localBranchName, string newLocalBranchName) =>
        IndexWrite(
            "Renaming branch",
            RepositoryAreas.Branches | RepositoryAreas.Head,
            (git, location) => git.RenameBranchAsync(location.WorkingTree, localBranchName, newLocalBranchName));

    public static GitOperation DeleteBranch(string localBranchName) =>
        IndexWrite("Deleting branch", RepositoryAreas.Branches, (git, location) => git.DeleteBranchAsync(location.WorkingTree, localBranchName));

    public static GitOperation ForceDeleteBranch(string localBranchName) =>
        IndexWrite("Deleting branch", RepositoryAreas.Branches, (git, location) => git.ForceDeleteBranchAsync(location.WorkingTree, localBranchName));

    public static GitOperation Merge(string branchName) =>
        IndexWrite("Merging", RepositoryAreas.All, (git, location) => git.MergeAsync(location.WorkingTree, branchName));

    public static GitOperation Abort(OperationInProgress operation) =>
        IndexWrite("Aborting", RepositoryAreas.All, (git, location) => git.AbortAsync(location.WorkingTree, operation));

    // A merge is concluded by Commit instead.
    public static GitOperation Continue(OperationInProgress operation) =>
        IndexWrite("Continuing", RepositoryAreas.All, (git, location) => git.ContinueAsync(location.WorkingTree, operation));

    public static GitOperation Stash(StashRequest request) =>
        IndexWrite("Stashing", RepositoryAreas.Status | RepositoryAreas.Stashes, (git, location) => git.StashAsync(location.WorkingTree, request));

    // Apply leaves the list as it is.
    // It still reads the list so that a refusal of StashWrite shows the list as it is now.
    public static GitOperation ApplyStash(Stash stash) =>
        StashWrite("Applying stash", RepositoryAreas.Status | RepositoryAreas.Stashes, stash, (git, location) => git.ApplyStashAsync(location.WorkingTree, stash.Index));

    // Git keeps the stash after a pop that stops on a conflict.
    // The pop starts no operation in progress and Repository therefore throws its failure.
    public static GitOperation PopStash(Stash stash) =>
        StashWrite("Popping stash", RepositoryAreas.Status | RepositoryAreas.Stashes, stash, (git, location) => git.PopStashAsync(location.WorkingTree, stash.Index));

    public static GitOperation DropStash(Stash stash) =>
        StashWrite("Dropping stash", RepositoryAreas.Stashes, stash, (git, location) => git.DropStashAsync(location.WorkingTree, stash.Index));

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

    // A fetch moves only the remote branches and the counts of commits ahead and behind.
    public static GitOperation Fetch { get; } =
        new(
            "Fetching",
            RepositoryAreas.Status | RepositoryAreas.Branches,
            RepositoryLocks.Remote,
            (git, location, onProgress, cancellationToken) => git.FetchAsync(location.WorkingTree, onProgress, cancellationToken));

    public static GitOperation DeleteRemoteBranch(string remoteName, string localBranchName) =>
        new(
            "Deleting remote branch",
            RepositoryAreas.Status | RepositoryAreas.Branches,
            RepositoryLocks.Remote,
            (git, location, onProgress, cancellationToken) => git.DeleteRemoteBranchAsync(location.WorkingTree, remoteName, localBranchName, onProgress, cancellationToken));

    public static GitOperation RefreshIndex { get; } =
        IndexWrite("Refreshing", RepositoryAreas.All, (git, location) => RefreshIndexUnlessLockedAsync(git, location.WorkingTree));

    private static GitOperation IndexWrite(string name, RepositoryAreas changedAreas, Func<IGitService, RepositoryLocation, Task> run) =>
        new(name, changedAreas, RepositoryLocks.Index, (git, location, _, _) => run(git, location));

    // A stash made in a terminal after the last read moves every older stash down a row.
    // Its stash@{N} would then name another stash and a drop would delete the wrong one.
    // The list is read again under the index lock and the stash has to be at its row still.
    // "rev-parse --verify --quiet stash@{N}" would exit with 128 and no message for a row past the end of the list.
    private static GitOperation StashWrite(string name, RepositoryAreas changedAreas, Stash stash, Func<IGitService, RepositoryLocation, Task> run) =>
        IndexWrite(name, changedAreas, async (git, location) =>
        {
            var stashes = await git.GetStashesAsync(location.WorkingTree, CancellationToken.None);
            if (stashes.ElementAtOrDefault(stash.Index)?.Id != stash.Id)
            {
                throw new InvalidOperationException("The stash list changed. Select the stash again.");
            }

            await run(git, location);
        });

    // A diff that changed after it was shown would make the selection point at other lines.
    // lazygit avoids the same problem by reading the diff again on every key.
    // A selection of every changed line runs the operation on the whole file, as lazygit does.
    // An added, deleted or mode-changed file then keeps its real state.
    private static GitOperation LineWrite(string name, ShownLineSelection shown, LinePatch patch) =>
        IndexWrite(name, RepositoryAreas.Status, async (git, location) =>
        {
            var current = await GetWorkingTreeDiffAsync(git, location, shown.Change, CancellationToken.None);
            if (current.Text != shown.ShownDiff)
            {
                throw new InvalidOperationException($"The diff of {shown.Change.Path} changed after it was shown. Select the lines again.");
            }

            var diff = DiffParser.Parse(shown.ShownDiff).Single();
            if (shown.Selection.CoversEveryChangedLineOf(diff))
            {
                await patch.WholeFile.Run(git, location, _ => { }, CancellationToken.None);
                return;
            }

            await patch.Apply(git, location.WorkingTree, patch.Build(shown.Change.Path, diff, shown.Selection));
        });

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

    private record ShownLineSelection(FileChange Change, string ShownDiff, LineSelection Selection);

    private record LinePatch(
        Func<string, FileDiff, LineSelection, string> Build,
        Func<IGitService, string, string, Task> Apply,
        GitOperation WholeFile);
}
