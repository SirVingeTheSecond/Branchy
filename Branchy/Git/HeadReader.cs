using Branchy.Git.Parsing;
using Branchy.Models;

namespace Branchy.Git;

// Reads the branch, the commit and the operation in progress with its merge message.
public class HeadReader(GitRunner runner)
{
    // "symbolic-ref --quiet" exits with 1 when HEAD names a commit instead of a branch.
    private const int NotSymbolicRefExitCode = 1;

    private const string MergeMessageFile = "MERGE_MSG";

    private const string RebaseHeadNameFile = "head-name";

    // "git am" uses the folder of an apply rebase and marks it with this file.
    private const string AmMarkerFile = "applying";

    // The first line of the todo file of the sequencer starts with the command of the next commit.
    private const string SequencerTodoFile = "todo";
    private static readonly string[] CherryPickTodoCommands = ["pick", "p"];
    private const string RevertTodoCommand = "revert";

    // Branchy reads the state from the git folder of the worktree the way git does in wt-status.c.
    // A linked worktree has its own HEAD and its own operation in progress.
    // A rebase detaches HEAD and names the branch it rebases in its head-name file.
    public async Task<RepositoryHead> ReadAsync(RepositoryLocation location, CancellationToken cancellationToken)
    {
        var workingTree = location.WorkingTree;
        var commitId = runner.ReadRevisionAsync(workingTree, Repository.HeadRevision, cancellationToken);
        var branchName = ReadBranchNameAsync(workingTree, cancellationToken);
        var operation = await ReadOperationInProgressAsync(location.GitFolder, workingTree, cancellationToken);
        var currentBranchName = await branchName;
        var shownBranchName = operation == OperationInProgress.Rebase ? ReadRebasedBranchName(location.GitFolder) : currentBranchName;
        if (operation != OperationInProgress.Merge)
        {
            return new RepositoryHead(shownBranchName, await commitId, operation);
        }

        // A merge that ends between the two reads leaves no MERGE_HEAD and no merge.
        var mergeSourceName = await ReadMergeSourceNameAsync(workingTree, cancellationToken);
        return new RepositoryHead(shownBranchName, await commitId, mergeSourceName is null ? OperationInProgress.None : operation, mergeSourceName);
    }

    // A merge that ends while the file is read leaves no message.
    public async Task<string?> ReadMergeMessageAsync(RepositoryLocation location)
    {
        try
        {
            return await File.ReadAllTextAsync(Path.Combine(location.GitFolder, MergeMessageFile));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // SourceGit names the merged branch from MERGE_HEAD as well.
    // "for-each-ref" lists refs/heads before refs/remotes and a local branch therefore wins over a remote one at the same commit.
    // BranchParser leaves out refs/remotes/origin/HEAD that would read "origin".
    private async Task<string?> ReadMergeSourceNameAsync(string workingTree, CancellationToken cancellationToken)
    {
        var mergeHead = await runner.ReadRevisionAsync(workingTree, OperationInProgressEntries.MergeHead, cancellationToken);
        if (mergeHead is null)
        {
            return null;
        }

        var branches = await runner.ReadOutputAsync(
            workingTree,
            ["for-each-ref", $"--points-at={mergeHead}", .. BranchParser.Arguments],
            cancellationToken);
        return BranchParser.Parse(branches).FirstOrDefault()?.Name ?? mergeHead[..RepositoryHead.ShortCommitIdLength];
    }

    // Several states can exist at once and the first match wins in the order of git's git-prompt.sh.
    // A rebase that stops at a merge commit also leaves MERGE_HEAD and continues with "rebase --continue".
    // CHERRY_PICK_HEAD and REVERT_HEAD are asked from git because with reftable they are not files.
    private async Task<OperationInProgress> ReadOperationInProgressAsync(string gitFolder, string workingTree, CancellationToken cancellationToken)
    {
        if (IsRebasing(gitFolder))
        {
            return OperationInProgress.Rebase;
        }

        if (File.Exists(Path.Combine(gitFolder, OperationInProgressEntries.MergeHead)))
        {
            return OperationInProgress.Merge;
        }

        if (await runner.ReadRevisionAsync(workingTree, OperationInProgressEntries.CherryPickHead, cancellationToken) is not null)
        {
            return OperationInProgress.CherryPick;
        }

        if (await runner.ReadRevisionAsync(workingTree, OperationInProgressEntries.RevertHead, cancellationToken) is not null)
        {
            return OperationInProgress.Revert;
        }

        return ReadSequencerOperation(gitFolder);
    }

    // After the user commits a resolved conflict in a cherry-pick or revert of several commits the head ref is gone.
    // The commits still to go keep the operation in progress.
    // Git's git-prompt.sh reads them from the todo file the same way.
    private static OperationInProgress ReadSequencerOperation(string gitFolder)
    {
        var todo = ReadFirstLineOrNull(Path.Combine(gitFolder, OperationInProgressEntries.Sequencer, SequencerTodoFile));
        var command = todo?.Split([' ', '\t'], 2)[0];
        if (command is null)
        {
            return OperationInProgress.None;
        }

        if (CherryPickTodoCommands.Contains(command))
        {
            return OperationInProgress.CherryPick;
        }

        return command == RevertTodoCommand ? OperationInProgress.Revert : OperationInProgress.None;
    }

    private static bool IsRebasing(string gitFolder)
    {
        var applyFolder = Path.Combine(gitFolder, OperationInProgressEntries.RebaseApply);
        var isApplyRebase = Directory.Exists(applyFolder) && !File.Exists(Path.Combine(applyFolder, AmMarkerFile));
        return isApplyRebase || Directory.Exists(Path.Combine(gitFolder, OperationInProgressEntries.RebaseMerge));
    }

    // A rebase of a detached HEAD writes "detached HEAD" instead of a branch.
    private static string? ReadRebasedBranchName(string gitFolder)
    {
        var headName = ReadFirstLineOrNull(Path.Combine(gitFolder, OperationInProgressEntries.RebaseMerge, RebaseHeadNameFile))
            ?? ReadFirstLineOrNull(Path.Combine(gitFolder, OperationInProgressEntries.RebaseApply, RebaseHeadNameFile));
        return BranchNameOf(headName);
    }

    // Git writes these files while an operation starts and deletes them when it ends.
    // A file that is missing, held open or about to be deleted reads as no file.
    // The change of the file makes the watcher read the head again.
    private static string? ReadFirstLineOrNull(string file)
    {
        try
        {
            return File.ReadLines(file).FirstOrDefault()?.Trim();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // "--short" would shorten main to "heads/main" when a tag is also called main.
    private async Task<string?> ReadBranchNameAsync(string workingTree, CancellationToken cancellationToken)
    {
        var branch = await runner.RunReadAsync(workingTree, ["symbolic-ref", "--quiet", Repository.HeadRevision], cancellationToken, NotSymbolicRefExitCode);
        return branch.ExitCode == GitRunner.SuccessExitCode ? BranchNameOf(branch.StandardOutput.Trim()) : null;
    }

    private static string? BranchNameOf(string? refName) =>
        refName is not null && refName.StartsWith(BranchParser.LocalRefPrefix, StringComparison.Ordinal) ? refName[BranchParser.LocalRefPrefix.Length..] : null;
}
