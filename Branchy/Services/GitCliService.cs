using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

public partial class GitCliService : IGitService
{
    // "rev-parse --verify --quiet" exits with 1 when the revision does not exist, such as HEAD before the first commit.
    private const int MissingObjectExitCode = 1;

    // "symbolic-ref --quiet" exits with 1 when HEAD names a commit instead of a branch.
    private const int NotSymbolicRefExitCode = 1;

    // "config --get-regexp" exits with 1 when no setting matches.
    private const int NoMatchingConfigExitCode = 1;

    // "check-ref-format --branch" exits with 128 when the name is not a valid branch name.
    private const int InvalidBranchNameExitCode = 128;

    // "config --get" exits with 1 when the setting is not set.
    private const int MissingConfigExitCode = 1;

    // "merge-tree --write-tree" exits with 1 when the merge has conflicts.
    private const int MergeConflictsExitCode = 1;

    // Git Extensions stops at the same number.
    private const int MaxLogCommits = 100_000;
    private const string ContextLines = "-U3";

    // "diff --no-index" exits with 1 when the files differ.
    private const int NoIndexDifferencesExitCode = 1;

    private const string ApplyWhitespace = "--whitespace=nowarn";

    private const string StandardInputFile = "-";

    private const string MergeMessageFile = "MERGE_MSG";

    private const string RebaseHeadNameFile = "head-name";

    // "git am" uses the folder of an apply rebase and marks it with this file.
    private const string AmMarkerFile = "applying";

    // The first line of the todo file of the sequencer starts with the command of the next commit.
    private const string SequencerTodoFile = "todo";
    private static readonly string[] CherryPickTodoCommands = ["pick", "p"];
    private const string RevertTodoCommand = "revert";

    // Six retries from 50 milliseconds wait about three seconds in all.
    private const int LockRetries = 6;
    private static readonly TimeSpan FirstLockRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan[] LockRetryDelays =
        [.. Enumerable.Range(0, LockRetries).Select(retry => FirstLockRetryDelay * (1 << retry))];

    private readonly GitRunner _runner;

    // Without the variables of AskpassServer git asks only through a credential manager with its own window.
    public GitCliService(IReadOnlyDictionary<string, string>? askpassVariables = null)
    {
        _runner = new GitRunner(askpassVariables ?? ReadOnlyDictionary<string, string>.Empty);
    }

    public event Action<GitCommandRecord>? CommandLogged
    {
        add => _runner.CommandLogged += value;
        remove => _runner.CommandLogged -= value;
    }

    // Git runs in the temporary folder because the version does not depend on a repository.
    public async Task<Version> GetVersionAsync()
    {
        var output = await ReadAsync(Path.GetTempPath(), ["--version"], CancellationToken.None);
        var match = VersionPattern().Match(output);
        return match.Success
            ? new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value))
            : throw new FormatException($"Unexpected output of git --version: {output}");
    }

    // Git prints one path per line in the order of the options.
    public async Task<RepositoryLocation> GetLocationAsync(string folder)
    {
        var output = await ReadAsync(
            folder,
            ["rev-parse", "--path-format=absolute", "--show-toplevel", "--git-dir", "--git-common-dir"],
            CancellationToken.None);
        var paths = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Path.GetFullPath)
            .ToList();
        return new RepositoryLocation(paths[0], paths[1], paths[2], await IsPartialCloneAsync(paths[0]));
    }

    // "--no-optional-locks" keeps the frequent status reads from taking the index lock that a git command in a terminal needs.
    public async Task<RepositoryStatus> GetStatusAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var output = await ReadAsync(
            repositoryPath,
            ["--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z"],
            cancellationToken);
        return GitStatusParser.Parse(output);
    }

    // "git branch" would add a line such as "(HEAD detached at 1a2b3c)" for a detached HEAD.
    // "for-each-ref" lists only real branches.
    public async Task<IReadOnlyList<Branch>> GetBranchesAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var output = await ReadAsync(
            repositoryPath,
            ["for-each-ref", .. GitBranchParser.Arguments],
            cancellationToken);
        return GitBranchParser.Parse(output);
    }

    // Branchy reads the state from the git folder of the worktree the way git does in wt-status.c.
    // A linked worktree has its own HEAD and its own operation in progress.
    // A rebase detaches HEAD and names the branch it rebases in its head-name file.
    public async Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken)
    {
        var path = location.WorkingTree;
        var commitId = ReadRevisionAsync(path, Repository.HeadRevision, cancellationToken);
        var branchName = ReadBranchNameAsync(path, cancellationToken);
        var operation = await GetOperationInProgressAsync(location.GitFolder, path, cancellationToken);
        var currentBranchName = await branchName;
        var shownBranchName = operation == OperationInProgress.Rebase ? ReadRebasedBranchName(location.GitFolder) : currentBranchName;
        if (operation != OperationInProgress.Merge)
        {
            return new RepositoryHead(shownBranchName, await commitId, operation);
        }

        // A merge that ends between the two reads leaves no MERGE_HEAD and no merge.
        var mergeSourceName = await ReadMergeSourceNameAsync(path, cancellationToken);
        return new RepositoryHead(shownBranchName, await commitId, mergeSourceName is null ? OperationInProgress.None : operation, mergeSourceName);
    }

    // "--no-show-signature" keeps a user's log.showSignature from adding signature lines to the entries.
    public async Task<IReadOnlyList<StashEntry>> GetStashesAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var output = await ReadAsync(
            repositoryPath,
            ["stash", "list", "-z", "--no-show-signature", GitStashParser.Format],
            cancellationToken);
        return GitStashParser.Parse(output);
    }

    // The graph layout needs every commit after all its children.
    // "--topo-order" lists them in that order.
    // Git's default order breaks that when a commit's date is older than its parent's.
    // The commit HEAD points at is passed by its id because git fails on HEAD before the first commit.
    // A detached HEAD still gets its label from "--decorate-refs=HEAD".
    // "--branches --remotes --tags" leaves out the stash and notes that "--all" would add.
    public Task ReadLogAsync(string repositoryPath, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            new GitCommand(
                repositoryPath,
                [
                    "log", "--no-color", "--no-show-signature", "--encoding=UTF-8", "--topo-order", $"--max-count={MaxLogCommits}",
                    "--decorate=full", "--decorate-refs=HEAD", "--decorate-refs=refs/heads", "--decorate-refs=refs/remotes", "--decorate-refs=refs/tags",
                    $"--format={LogParser.Format}", "--branches", "--remotes", "--tags", .. headCommitId is null ? Array.Empty<string>() : [headCommitId], "--"
                ])
            {
                Timeout = GitRunner.ReadTimeout,
                OnOutputLine = line => onCommit(LogParser.Parse(line))
            },
            cancellationToken);

    // The plumbing commands "diff-files" and "diff-index" ignore the user's diff settings such as diff.noprefix or a diff tool.
    // Porcelain "git diff" would also take the index lock to rewrite file times that are out of date.
    // Every hunk gets three lines of context whatever the user's diff.context says.
    // A patch of selected lines then has context that git apply checks.
    public Task<DiffRead> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        ReadDiffAsync(location, ["diff-files", "-p", ContextLines, "--", relativePath], cancellationToken);

    // "diff-files" lists only tracked files.
    // "diff --no-index" compares the file with no file and works outside the index.
    // It is porcelain and its options turn off the user's diff settings that change the output.
    public Task<DiffRead> GetUntrackedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        ReadDiffAsync(
            location,
            ["diff", "--no-index", "--no-color", "--no-ext-diff", "--default-prefix", ContextLines, "--", DiffParser.NoFile, relativePath],
            cancellationToken,
            NoIndexDifferencesExitCode);

    public async Task<DiffRead> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken)
    {
        var headTree = await GetHeadTreeAsync(location.WorkingTree, cancellationToken);
        return await ReadDiffAsync(location, ["diff-index", "--cached", "-p", ContextLines, headTree, "--", relativePath], cancellationToken);
    }

    // A merge lists only what the merged branch brought, as "git show --first-parent" does.
    // A combined diff of all parents would have a column of signs per parent that the diff pane does not parse.
    // Both reads go through ReadDiffAsync so that a partial clone can download the files without a timeout.
    public async Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(RepositoryLocation location, Commit commit, CancellationToken cancellationToken)
    {
        var read = await ReadDiffAsync(
            location, ["diff-tree", "-r", "-z", "--no-commit-id", "--name-status", "-M", .. ComparedCommits(commit)], cancellationToken);
        return read.IsOverLimit
            ? throw new InvalidOperationException($"The list of the files that commit {commit.ShortId} changed is larger than the limit of {DiffRead.MaxDiffMebibytes} MiB.")
            : DiffTreeParser.Parse(read.Text);
    }

    // Git detects a rename only when both of its paths pass the path filter.
    public Task<DiffRead> GetCommitDiffAsync(RepositoryLocation location, Commit commit, CommitFileChange file, CancellationToken cancellationToken) =>
        ReadDiffAsync(
            location,
            ["diff-tree", "-p", "--no-commit-id", "-M", ContextLines, .. ComparedCommits(commit), "--", file.Path, .. file.OriginalPath is null ? Array.Empty<string>() : [file.OriginalPath]],
            cancellationToken);

    // A root commit and a commit at the boundary of a shallow clone have no parent.
    // "--root" compares them with the empty tree.
    private static string[] ComparedCommits(Commit commit) =>
        commit.ParentIds is [var firstParent, ..] ? [firstParent, commit.Id] : ["--root", commit.Id];

    // A promisor remote makes the repository a partial clone.
    // Git downloads a missing file from that remote when a diff needs it.
    private async Task<bool> IsPartialCloneAsync(string repositoryPath)
    {
        var promisors = await RunReadAsync(
            repositoryPath, ["config", "--get-regexp", @"^remote\..*\.promisor$"], CancellationToken.None, NoMatchingConfigExitCode);
        return promisors.ExitCode == GitRunner.SuccessExitCode;
    }

    // Without "--ff" a pull into a diverged branch fails when the user has not configured pull.rebase.
    // Git prints progress only to a terminal unless "--progress" asks for it.
    public Task PullAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(repositoryPath, ["pull", "--ff", "--progress"], onProgress, cancellationToken);

    public Task PushAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(repositoryPath, ["-c", "push.autoSetupRemote=true", "push", "--progress"], onProgress, cancellationToken);

    // "--prune" applies even when the user's fetch.prune is false.
    // A branch deleted on the remote would otherwise stay in the list until the user prunes by hand.
    public Task FetchAsync(string repositoryPath, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(repositoryPath, ["fetch", "--all", "--prune", "--progress"], onProgress, cancellationToken);

    // The full name keeps git from deleting a tag of the same name.
    // The remote accepts the delete of a branch it no longer has with a warning.
    public Task DeleteRemoteBranchAsync(
        string repositoryPath, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(
            repositoryPath, ["push", "--progress", remoteName, "--delete", GitBranchParser.LocalRefPrefix + localBranchName], onProgress, cancellationToken);

    // A name that only a remote has creates a local branch that tracks the remote one.
    public Task SwitchAsync(string repositoryPath, string localBranchName) =>
        WriteAsync(repositoryPath, ["switch", localBranchName]);

    // GitHub Desktop leaves out the upstream when it branches from a remote branch.
    // Push sets the upstream to the new name through push.autoSetupRemote.
    // "--no-track" also overrides a branch.autoSetupMerge of "always" or "inherit" for a local start point.
    public Task CreateBranchAsync(string repositoryPath, string localBranchName, string startPoint) =>
        WriteAsync(repositoryPath, ["branch", "--no-track", localBranchName, startPoint]);

    public Task SwitchToNewBranchAsync(string repositoryPath, string localBranchName, string startPoint) =>
        WriteAsync(repositoryPath, ["switch", "--no-track", "-c", localBranchName, startPoint]);

    // "-m" refuses to overwrite another branch where "-M" would replace it.
    public Task RenameBranchAsync(string repositoryPath, string localBranchName, string newLocalBranchName) =>
        WriteAsync(repositoryPath, ["branch", "-m", localBranchName, newLocalBranchName]);

    public Task DeleteBranchAsync(string repositoryPath, string localBranchName) =>
        WriteAsync(repositoryPath, ["branch", "-d", localBranchName]);

    public Task ForceDeleteBranchAsync(string repositoryPath, string localBranchName) =>
        WriteAsync(repositoryPath, ["branch", "-D", localBranchName]);

    // "--branch" refuses a leading dash that "refs/heads/<name>" would allow.
    // It runs in the repository because it expands "@{-1}" to the branch checked out before the current one.
    public async Task<string?> FormatBranchNameAsync(string repositoryPath, string typedName)
    {
        var result = await RunReadAsync(
            repositoryPath, ["check-ref-format", "--branch", typedName], CancellationToken.None, InvalidBranchNameExitCode);
        return result.ExitCode == GitRunner.SuccessExitCode ? result.Output.Trim() : null;
    }

    public Task StageAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["add", "--", relativePath]);

    // "restore --staged" needs a HEAD to restore the index from and fails before the first commit.
    // The paths go through standard input because Windows limits a command line to about 32,000 characters.
    public Task UnstageAsync(string repositoryPath, IReadOnlyList<string> relativePaths) =>
        WriteAsync(
            repositoryPath,
            ["reset", "--pathspec-from-file=-", "--pathspec-file-nul"],
            standardInput: string.Join('\0', relativePaths));

    public Task StageAllAsync(string repositoryPath) =>
        WriteAsync(repositoryPath, ["add", "--all"]);

    // The patch goes through standard input as git-gui and GitHub Desktop pass it.
    // "--whitespace=nowarn" keeps a user's apply.whitespace from refusing or changing the lines.
    public Task StagePatchAsync(string repositoryPath, string patch) =>
        WriteAsync(repositoryPath, ["apply", "--cached", ApplyWhitespace, StandardInputFile], standardInput: patch);

    public Task UnstagePatchAsync(string repositoryPath, string patch) =>
        WriteAsync(repositoryPath, ["apply", "--cached", "--reverse", ApplyWhitespace, StandardInputFile], standardInput: patch);

    public Task DiscardPatchAsync(string repositoryPath, string patch) =>
        WriteAsync(repositoryPath, ["apply", "--reverse", ApplyWhitespace, StandardInputFile], standardInput: patch);

    public Task UnstageAllAsync(string repositoryPath) =>
        WriteAsync(repositoryPath, ["reset"]);

    // The file stays conflicted until it is staged.
    public Task CheckoutSideAsync(string repositoryPath, string relativePath, ConflictSide side) =>
        WriteAsync(repositoryPath, ["checkout", SideOption(side), "--", relativePath]);

    public Task RemoveAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["rm", "--quiet", "--", relativePath]);

    // An empty merge.tool counts as none because git would then guess a tool.
    public async Task<string?> GetMergeToolAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var result = await RunReadAsync(repositoryPath, ["config", "--get", "merge.tool"], cancellationToken, MissingConfigExitCode);
        var mergeTool = result.Output.Trim();
        return result.ExitCode == GitRunner.SuccessExitCode && mergeTool.Length > 0 ? mergeTool : null;
    }

    // GitRunner closes standard input and a later question of git reads its end instead of waiting.
    public Task RunMergeToolAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["mergetool", "--no-prompt", "--", relativePath]);

    // "merge-tree" merges in memory and leaves the index and the working tree alone.
    // On conflicts it prints the id of the merged tree and then each conflicted path.
    // GitHub Desktop asks merge-tree the same way before a merge.
    public async Task<IReadOnlyList<string>> GetMergeConflictsAsync(string repositoryPath, string branchName, CancellationToken cancellationToken)
    {
        var result = await RunReadAsync(
            repositoryPath,
            ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", Repository.HeadRevision, branchName],
            cancellationToken,
            MergeConflictsExitCode);
        return result.ExitCode == GitRunner.SuccessExitCode
            ? []
            : [.. result.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries).Skip(1)];
    }

    // "--no-edit" keeps git's message where GIT_EDITOR would otherwise decide.
    // Git fast-forwards when it can unless the user's merge.ff says otherwise.
    public Task MergeAsync(string repositoryPath, string branchName) =>
        WriteAsync(repositoryPath, ["merge", "--no-edit", branchName]);

    // A merge that ends while the file is read leaves no message.
    public async Task<string?> GetMergeMessageAsync(RepositoryLocation location)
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

    public Task AbortAsync(string repositoryPath, OperationInProgress operation) =>
        WriteAsync(repositoryPath, [CommandOf(operation), "--abort"]);

    // GIT_EDITOR keeps the message git prepared for each commit.
    public Task ContinueAsync(string repositoryPath, OperationInProgress operation) =>
        WriteAsync(repositoryPath, [CommandOf(operation), "--continue"]);

    public Task RestoreAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["restore", "--worktree", "--", relativePath]);

    public Task DeleteUntrackedAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["clean", "--force", "--", relativePath]);

    public Task CommitAsync(string repositoryPath, string message) =>
        WriteAsync(repositoryPath, ["commit", "--file=-"], standardInput: message);

    // Without a message git writes "WIP on branch: commit subject".
    // Git deletes the stashed untracked files with the pathspec ":/".
    // GIT_LITERAL_PATHSPECS of GitRunner would make that pathspec match nothing and leave the files behind.
    public Task StashAsync(string repositoryPath, StashRequest request)
    {
        List<string> arguments = ["--no-literal-pathspecs", "stash", "push"];
        if (request.IncludeUntracked)
        {
            arguments.Add("--include-untracked");
        }

        if (request.Message.Length > 0)
        {
            arguments.AddRange(["-m", request.Message]);
        }

        return WriteAsync(repositoryPath, arguments);
    }

    // Without "--index" git restores staged changes as unstaged ones.
    // With it git refuses a stash whose index no longer applies where a plain apply succeeds.
    public Task ApplyStashAsync(string repositoryPath, int stashIndex) =>
        WriteAsync(repositoryPath, ["stash", "apply", StashRevision(stashIndex)]);

    public Task PopStashAsync(string repositoryPath, int stashIndex) =>
        WriteAsync(repositoryPath, ["stash", "pop", StashRevision(stashIndex)]);

    public Task DropStashAsync(string repositoryPath, int stashIndex) =>
        WriteAsync(repositoryPath, ["stash", "drop", StashRevision(stashIndex)]);

    // A status skips a file whose time saved in the index still matches.
    // A status with "--no-optional-locks" never saves new times.
    // "-q" and "--unmerged" keep the refresh from failing on a changed or conflicted file.
    // Branchy runs it on its own and leaves it out of the command log.
    // It tries the index lock once and skips the retries of RunWriteAsync.
    // The caller goes ahead without the new times when the lock is taken.
    public Task RefreshIndexAsync(string repositoryPath) =>
        _runner.RunAsync(new GitCommand(repositoryPath, ["update-index", "-q", "--unmerged", "--refresh"]), CancellationToken.None);

    // Git refuses to run inside a repository it does not trust yet.
    // It changes the global settings and no repository's command log shows it.
    public Task AddSafeDirectoryAsync(string repositoryPath) =>
        RunWriteAsync(new GitCommand(Path.GetTempPath(), ["config", "--global", "--add", "safe.directory", repositoryPath]), CancellationToken.None);

    // A diff in a partial clone may download the file and gets no timeout.
    private async Task<DiffRead> ReadDiffAsync(
        RepositoryLocation location,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        params int[] otherSuccessExitCodes)
    {
        var command = new GitCommand(location.WorkingTree, arguments)
        {
            Timeout = location.IsPartialClone ? null : GitRunner.ReadTimeout,
            OutputLimit = DiffRead.MaxDiffLength,
            SuccessExitCodes = SuccessExitCodesWith(otherSuccessExitCodes)
        };
        var result = await _runner.RunAsync(command, cancellationToken);
        return new DiffRead(result.Output, result.IsOverLimit);
    }

    // Before the first commit HEAD has no tree.
    // The staged files are then compared with the empty tree, whose id git computes for the repository's hash.
    private async Task<string> GetHeadTreeAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var head = await RunReadAsync(
            repositoryPath, ["rev-parse", "--verify", "--quiet", $"{Repository.HeadRevision}^{{tree}}"], cancellationToken, MissingObjectExitCode);
        if (head.ExitCode == GitRunner.SuccessExitCode)
        {
            return head.Output.Trim();
        }

        var emptyTree = await ReadAsync(repositoryPath, ["hash-object", "-t", "tree", "--stdin"], cancellationToken);
        return emptyTree.Trim();
    }

    // SourceGit names the merged branch from MERGE_HEAD as well.
    // "for-each-ref" lists refs/heads before refs/remotes and a local branch therefore wins over a remote one at the same commit.
    // GitBranchParser leaves out refs/remotes/origin/HEAD that would read "origin".
    private async Task<string?> ReadMergeSourceNameAsync(string path, CancellationToken cancellationToken)
    {
        var mergeHead = await ReadRevisionAsync(path, OperationInProgressEntries.MergeHead, cancellationToken);
        if (mergeHead is null)
        {
            return null;
        }

        var branches = await ReadAsync(
            path,
            ["for-each-ref", $"--points-at={mergeHead}", .. GitBranchParser.Arguments],
            cancellationToken);
        return GitBranchParser.Parse(branches).FirstOrDefault()?.Name ?? mergeHead[..RepositoryHead.ShortCommitIdLength];
    }

    // Several states can exist at once and the first match wins in the order of git's git-prompt.sh.
    // A rebase that stops at a merge commit also leaves MERGE_HEAD and continues with "rebase --continue".
    // CHERRY_PICK_HEAD and REVERT_HEAD are asked from git because with reftable they are not files.
    private async Task<OperationInProgress> GetOperationInProgressAsync(string gitFolder, string path, CancellationToken cancellationToken)
    {
        if (IsRebasing(gitFolder))
        {
            return OperationInProgress.Rebase;
        }

        if (File.Exists(Path.Combine(gitFolder, OperationInProgressEntries.MergeHead)))
        {
            return OperationInProgress.Merge;
        }

        if (await ReadRevisionAsync(path, OperationInProgressEntries.CherryPickHead, cancellationToken) is not null)
        {
            return OperationInProgress.CherryPick;
        }

        if (await ReadRevisionAsync(path, OperationInProgressEntries.RevertHead, cancellationToken) is not null)
        {
            return OperationInProgress.Revert;
        }

        return GetSequencerOperation(gitFolder);
    }

    // After the user commits a resolved conflict in a cherry-pick or revert of several commits the head ref is gone.
    // The commits still to go keep the operation in progress.
    // Git's git-prompt.sh reads them from the todo file the same way.
    private static OperationInProgress GetSequencerOperation(string gitFolder)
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
    private async Task<string?> ReadBranchNameAsync(string path, CancellationToken cancellationToken)
    {
        var branch = await RunReadAsync(path, ["symbolic-ref", "--quiet", Repository.HeadRevision], cancellationToken, NotSymbolicRefExitCode);
        return branch.ExitCode == GitRunner.SuccessExitCode ? BranchNameOf(branch.Output.Trim()) : null;
    }

    private static string? BranchNameOf(string? refName) =>
        refName is not null && refName.StartsWith(GitBranchParser.LocalRefPrefix, StringComparison.Ordinal) ? refName[GitBranchParser.LocalRefPrefix.Length..] : null;

    private static string CommandOf(OperationInProgress operation) => operation switch
    {
        OperationInProgress.Merge => "merge",
        OperationInProgress.Rebase => "rebase",
        OperationInProgress.CherryPick => "cherry-pick",
        OperationInProgress.Revert => "revert",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "No operation is in progress.")
    };

    private static string SideOption(ConflictSide side) => side switch
    {
        ConflictSide.Ours => "--ours",
        ConflictSide.Theirs => "--theirs",
        _ => throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown conflict side.")
    };

    private static string StashRevision(int stashIndex) => $"stash@{{{stashIndex}}}";

    private async Task<string?> ReadRevisionAsync(string path, string revision, CancellationToken cancellationToken)
    {
        var result = await RunReadAsync(path, ["rev-parse", "--verify", "--quiet", revision], cancellationToken, MissingObjectExitCode);
        return result.ExitCode == GitRunner.SuccessExitCode ? result.Output.Trim() : null;
    }

    private async Task<string> ReadAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        (await RunReadAsync(workingDirectory, arguments, cancellationToken)).Output;

    private Task<GitResult> RunReadAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        params int[] otherSuccessExitCodes) =>
        _runner.RunAsync(
            new GitCommand(workingDirectory, arguments)
            {
                Timeout = GitRunner.ReadTimeout,
                SuccessExitCodes = SuccessExitCodesWith(otherSuccessExitCodes)
            },
            cancellationToken);

    private static HashSet<int> SuccessExitCodesWith(int[] otherSuccessExitCodes) => [GitRunner.SuccessExitCode, .. otherSuccessExitCodes];

    private Task WriteAsync(string workingDirectory, IReadOnlyList<string> arguments, string? standardInput = null) =>
        RunWriteAsync(new GitCommand(workingDirectory, arguments) { StandardInput = standardInput, IsLogged = true }, CancellationToken.None);

    // A cancelled pull can leave the index locked when it is killed while it merges.
    // The next write then names the lock file in its error.
    private Task WriteRemoteAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Action<GitProgress> onProgress,
        CancellationToken cancellationToken) =>
        RunWriteAsync(
            new GitCommand(workingDirectory, arguments)
            {
                IsLogged = true,
                OnErrorLine = line =>
                {
                    if (GitProgressParser.Parse(line) is { } step)
                    {
                        onProgress(step);
                    }
                }
            },
            cancellationToken);

    // A git command in a terminal or an editor's git integration can hold the index lock for a moment.
    // Git tries the lock once and fails.
    // Each try is a command of its own in the command log.
    private async Task RunWriteAsync(GitCommand command, CancellationToken cancellationToken)
    {
        foreach (var delay in LockRetryDelays)
        {
            try
            {
                await _runner.RunAsync(command, cancellationToken);
                return;
            }
            catch (GitException exception) when (exception.Kind == GitErrorKind.IndexLocked)
            {
                await Task.Delay(delay, cancellationToken);
            }
        }

        await _runner.RunAsync(command, cancellationToken);
    }

    [GeneratedRegex(@"(\d+)\.(\d+)\.(\d+)")]
    private static partial Regex VersionPattern();
}
