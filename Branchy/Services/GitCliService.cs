using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

public partial class GitCliService : IGitService
{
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
    private const string ThreeContextLinesOption = "-U3";

    // "diff --no-index" exits with 1 when the files differ.
    private const int NoIndexDifferencesExitCode = 1;

    // Git reads this name as no file on every platform.
    private const string NoFile = "/dev/null";

    private const string NoWhitespaceWarningsOption = "--whitespace=nowarn";

    private const string StandardInputFile = "-";

    // Six retries from 50 milliseconds wait about three seconds in all.
    private const int LockRetries = 6;
    private static readonly TimeSpan FirstLockRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan[] LockRetryDelays =
        [.. Enumerable.Range(0, LockRetries).Select(retry => FirstLockRetryDelay * (1 << retry))];

    private readonly GitRunner _runner;
    private readonly HeadReader _headReader;

    // Without the variables of AskpassServer git asks only through a credential manager with its own window.
    public GitCliService(IReadOnlyDictionary<string, string>? askpassVariables = null)
    {
        _runner = new GitRunner(askpassVariables ?? ReadOnlyDictionary<string, string>.Empty);
        _headReader = new HeadReader(_runner);
    }

    public event Action<CommandLogEntry>? CommandLogged
    {
        add => _runner.CommandLogged += value;
        remove => _runner.CommandLogged -= value;
    }

    // Git runs in the temporary folder because the version does not depend on a repository.
    public async Task<Version> GetVersionAsync()
    {
        var output = await _runner.ReadOutputAsync(Path.GetTempPath(), ["--version"], CancellationToken.None);
        var match = VersionPattern().Match(output);
        return match.Success
            ? new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value))
            : throw new FormatException($"Unexpected output of git --version: {output}");
    }

    // Git prints one path per line in the order of the options.
    public async Task<RepositoryLocation> GetLocationAsync(string folder)
    {
        var output = await _runner.ReadOutputAsync(
            folder,
            ["rev-parse", "--path-format=absolute", "--show-toplevel", "--git-dir", "--git-common-dir"],
            CancellationToken.None);
        var paths = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Path.GetFullPath)
            .ToList();
        return new RepositoryLocation(paths[0], paths[1], paths[2], await IsPartialCloneAsync(paths[0]));
    }

    // "--no-optional-locks" keeps the frequent status reads from taking the index lock that a git command in a terminal needs.
    public async Task<RepositoryStatus> GetStatusAsync(string workingTree, CancellationToken cancellationToken)
    {
        var output = await _runner.ReadOutputAsync(
            workingTree,
            ["--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z"],
            cancellationToken);
        return StatusParser.Parse(output);
    }

    // "git branch" would add a line such as "(HEAD detached at 1a2b3c)" for a detached HEAD.
    // "for-each-ref" lists only real branches.
    public async Task<IReadOnlyList<Branch>> GetBranchesAsync(string workingTree, CancellationToken cancellationToken)
    {
        var output = await _runner.ReadOutputAsync(
            workingTree,
            ["for-each-ref", .. BranchParser.Arguments],
            cancellationToken);
        return BranchParser.Parse(output);
    }

    public Task<RepositoryHead> GetHeadAsync(RepositoryLocation location, CancellationToken cancellationToken) =>
        _headReader.ReadAsync(location, cancellationToken);

    // "--no-show-signature" keeps a user's log.showSignature from adding signature lines to the entries.
    public async Task<IReadOnlyList<Stash>> GetStashesAsync(string workingTree, CancellationToken cancellationToken)
    {
        var output = await _runner.ReadOutputAsync(
            workingTree,
            ["stash", "list", "-z", "--no-show-signature", StashParser.FormatOption],
            cancellationToken);
        return StashParser.Parse(output);
    }

    // The graph layout needs every commit after all its children.
    // "--topo-order" lists them in that order.
    // Git's default order breaks that when a commit's date is older than its parent's.
    // The commit HEAD points at is passed by its id because git fails on HEAD before the first commit.
    // A detached HEAD still gets its label from "--decorate-refs=HEAD".
    // "--branches --remotes --tags" leaves out the stash and notes that "--all" would add.
    public Task ReadLogAsync(string workingTree, string? headCommitId, Action<Commit> onCommit, CancellationToken cancellationToken) =>
        _runner.RunAsync(
            new GitCommand(
                workingTree,
                [
                    "log", "--no-color", "--no-show-signature", "--encoding=UTF-8", "--topo-order", $"--max-count={MaxLogCommits}",
                    "--decorate=full", "--decorate-refs=HEAD", "--decorate-refs=refs/heads", "--decorate-refs=refs/remotes", "--decorate-refs=refs/tags",
                    LogParser.FormatOption, "--branches", "--remotes", "--tags", .. headCommitId is null ? Array.Empty<string>() : [headCommitId], "--"
                ])
            {
                Timeout = GitRunner.ReadTimeout,
                OnOutputLine = line => onCommit(LogParser.Parse(line))
            },
            cancellationToken);

    public Task<DiffOutput> GetWorkingTreeDiffAsync(RepositoryLocation location, FileChange change, CancellationToken cancellationToken)
    {
        if (change.IsStaged)
        {
            return ReadStagedDiffAsync(location, change.Path, cancellationToken);
        }

        return change.Kind == FileChangeKind.Untracked
            ? ReadUntrackedDiffAsync(location, change.Path, cancellationToken)
            : ReadUnstagedDiffAsync(location, change.Path, cancellationToken);
    }

    // The plumbing commands "diff-files" and "diff-index" ignore the user's diff settings such as diff.noprefix or a diff tool.
    // Porcelain "git diff" would also take the index lock to rewrite file times that are out of date.
    // Every hunk gets three lines of context whatever the user's diff.context says.
    // A patch of selected lines then has context that git apply checks.
    private Task<DiffOutput> ReadUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        ReadDiffAsync(location, ["diff-files", "-p", ThreeContextLinesOption, "--", relativePath], cancellationToken);

    // "diff-files" lists only tracked files.
    // "diff --no-index" compares the file with no file and works outside the index.
    // It is porcelain and its options turn off the user's diff settings that change the output.
    private Task<DiffOutput> ReadUntrackedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        ReadDiffAsync(
            location,
            ["diff", "--no-index", "--no-color", "--no-ext-diff", "--default-prefix", ThreeContextLinesOption, "--", NoFile, relativePath],
            cancellationToken,
            NoIndexDifferencesExitCode);

    private async Task<DiffOutput> ReadStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken)
    {
        var headTree = await ReadHeadTreeAsync(location.WorkingTree, cancellationToken);
        return await ReadDiffAsync(location, ["diff-index", "--cached", "-p", ThreeContextLinesOption, headTree, "--", relativePath], cancellationToken);
    }

    // A combined diff of all parents would have a column of signs per parent that the diff pane does not parse.
    // Both reads go through ReadDiffAsync so that a partial clone can download the files without a timeout.
    public async Task<IReadOnlyList<CommitFileChange>> GetCommitFilesAsync(RepositoryLocation location, CommitComparison comparison, CancellationToken cancellationToken)
    {
        var output = await ReadDiffAsync(
            location, ["diff-tree", "-r", "-z", "--no-commit-id", "--name-status", "-M", .. ComparedCommits(comparison)], cancellationToken);
        return output.IsOverLimit
            ? throw new InvalidOperationException($"The list of the files that commit {comparison.Id} changed is larger than the limit of {DiffOutput.MaxDiffMebibytes} MiB.")
            : DiffTreeParser.Parse(output.Text);
    }

    // Git detects a rename only when both of its paths pass the path filter.
    public Task<DiffOutput> GetCommitDiffAsync(RepositoryLocation location, CommitComparison comparison, CommitFileChange file, CancellationToken cancellationToken) =>
        ReadDiffAsync(
            location,
            ["diff-tree", "-p", "--no-commit-id", "-M", ThreeContextLinesOption, .. ComparedCommits(comparison), "--", file.Path, .. file.OriginalPath is null ? Array.Empty<string>() : [file.OriginalPath]],
            cancellationToken);

    // A root commit and a commit at the boundary of a shallow clone have no parent.
    // "--root" compares them with the empty tree.
    private static string[] ComparedCommits(CommitComparison comparison) =>
        comparison.ParentId is null ? ["--root", comparison.Id] : [comparison.ParentId, comparison.Id];

    // A promisor remote makes the repository a partial clone.
    // Git downloads a missing file from that remote when a diff needs it.
    private async Task<bool> IsPartialCloneAsync(string workingTree)
    {
        var promisors = await _runner.RunReadAsync(
            workingTree, ["config", "--get-regexp", @"^remote\..*\.promisor$"], CancellationToken.None, NoMatchingConfigExitCode);
        return promisors.ExitCode == GitRunner.SuccessExitCode;
    }

    // Without "--ff" a pull into a diverged branch fails when the user has not configured pull.rebase.
    // Git prints progress only to a terminal unless "--progress" asks for it.
    public Task PullAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(workingTree, ["pull", "--ff", "--progress"], onProgress, cancellationToken);

    public Task PushAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(workingTree, ["-c", "push.autoSetupRemote=true", "push", "--progress"], onProgress, cancellationToken);

    // "--prune" applies even when the user's fetch.prune is false.
    // A branch deleted on the remote would otherwise stay in the list until the user prunes by hand.
    public Task FetchAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(workingTree, ["fetch", "--all", "--prune", "--progress"], onProgress, cancellationToken);

    // The full name keeps git from deleting a tag of the same name.
    // The remote accepts the delete of a branch it no longer has with a warning.
    public Task DeleteRemoteBranchAsync(
        string workingTree, string remoteName, string localBranchName, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(
            workingTree, ["push", "--progress", remoteName, "--delete", BranchParser.LocalRefPrefix + localBranchName], onProgress, cancellationToken);

    // A name that only a remote has creates a local branch that tracks the remote one.
    public Task SwitchAsync(string workingTree, string localBranchName) =>
        WriteAsync(workingTree, ["switch", localBranchName]);

    // GitHub Desktop leaves out the upstream when it branches from a remote branch.
    // Push sets the upstream to the new name through push.autoSetupRemote.
    // "--no-track" also overrides a branch.autoSetupMerge of "always" or "inherit" for a local start point.
    public Task CreateBranchAsync(string workingTree, string localBranchName, string startPoint) =>
        WriteAsync(workingTree, ["branch", "--no-track", localBranchName, startPoint]);

    public Task SwitchToNewBranchAsync(string workingTree, string localBranchName, string startPoint) =>
        WriteAsync(workingTree, ["switch", "--no-track", "-c", localBranchName, startPoint]);

    // "-m" refuses to overwrite another branch where "-M" would replace it.
    public Task RenameBranchAsync(string workingTree, string localBranchName, string newLocalBranchName) =>
        WriteAsync(workingTree, ["branch", "-m", localBranchName, newLocalBranchName]);

    public Task DeleteBranchAsync(string workingTree, string localBranchName) =>
        WriteAsync(workingTree, ["branch", "-d", localBranchName]);

    public Task ForceDeleteBranchAsync(string workingTree, string localBranchName) =>
        WriteAsync(workingTree, ["branch", "-D", localBranchName]);

    // "--branch" refuses a leading dash that "refs/heads/<name>" would allow.
    // It runs in the repository because it expands "@{-1}" to the branch checked out before the current one.
    public async Task<string?> FormatBranchNameAsync(string workingTree, string typedName)
    {
        var result = await _runner.RunReadAsync(
            workingTree, ["check-ref-format", "--branch", typedName], CancellationToken.None, InvalidBranchNameExitCode);
        return result.ExitCode == GitRunner.SuccessExitCode ? result.StandardOutput.Trim() : null;
    }

    public Task StageAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["add", "--", relativePath]);

    // "restore --staged" needs a HEAD to restore the index from and fails before the first commit.
    // The paths go through standard input because Windows limits a command line to about 32,000 characters.
    public Task UnstageAsync(string workingTree, IReadOnlyList<string> relativePaths) =>
        WriteAsync(
            workingTree,
            ["reset", "--pathspec-from-file=-", "--pathspec-file-nul"],
            standardInput: string.Join('\0', relativePaths));

    public Task StageAllAsync(string workingTree) =>
        WriteAsync(workingTree, ["add", "--all"]);

    // The patch goes through standard input as git-gui and GitHub Desktop pass it.
    // "--whitespace=nowarn" keeps a user's apply.whitespace from refusing or changing the lines.
    public Task StagePatchAsync(string workingTree, string patch) =>
        WriteAsync(workingTree, ["apply", "--cached", NoWhitespaceWarningsOption, StandardInputFile], standardInput: patch);

    public Task UnstagePatchAsync(string workingTree, string patch) =>
        WriteAsync(workingTree, ["apply", "--cached", "--reverse", NoWhitespaceWarningsOption, StandardInputFile], standardInput: patch);

    public Task DiscardPatchAsync(string workingTree, string patch) =>
        WriteAsync(workingTree, ["apply", "--reverse", NoWhitespaceWarningsOption, StandardInputFile], standardInput: patch);

    public Task UnstageAllAsync(string workingTree) =>
        WriteAsync(workingTree, ["reset"]);

    // The file stays conflicted until it is staged.
    public Task CheckoutSideAsync(string workingTree, string relativePath, ConflictSide side) =>
        WriteAsync(workingTree, ["checkout", SideOption(side), "--", relativePath]);

    public Task RemoveAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["rm", "--quiet", "--", relativePath]);

    // An empty merge.tool counts as none because git would then guess a tool.
    public async Task<string?> GetMergeToolAsync(string workingTree, CancellationToken cancellationToken)
    {
        var result = await _runner.RunReadAsync(workingTree, ["config", "--get", "merge.tool"], cancellationToken, MissingConfigExitCode);
        var mergeTool = result.StandardOutput.Trim();
        return result.ExitCode == GitRunner.SuccessExitCode && mergeTool.Length > 0 ? mergeTool : null;
    }

    // GitRunner closes standard input and a later question of git reads its end instead of waiting.
    public Task RunMergeToolAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["mergetool", "--no-prompt", "--", relativePath]);

    // "merge-tree" merges in memory and leaves the index and the working tree alone.
    // On conflicts it prints the id of the merged tree and then each conflicted path.
    // GitHub Desktop asks merge-tree the same way before a merge.
    public async Task<IReadOnlyList<string>> GetMergeConflictsAsync(string workingTree, string branchName, CancellationToken cancellationToken)
    {
        var result = await _runner.RunReadAsync(
            workingTree,
            ["merge-tree", "--write-tree", "--name-only", "--no-messages", "-z", Repository.HeadRevision, branchName],
            cancellationToken,
            MergeConflictsExitCode);
        return result.ExitCode == GitRunner.SuccessExitCode
            ? []
            : [.. result.StandardOutput.Split('\0', StringSplitOptions.RemoveEmptyEntries).Skip(1)];
    }

    // "--no-edit" keeps git's message where GIT_EDITOR would otherwise decide.
    // Git fast-forwards when it can unless the user's merge.ff says otherwise.
    public Task MergeAsync(string workingTree, string branchName) =>
        WriteAsync(workingTree, ["merge", "--no-edit", branchName]);

    public Task<string?> GetMergeMessageAsync(RepositoryLocation location) => _headReader.ReadMergeMessageAsync(location);

    public Task AbortAsync(string workingTree, OperationInProgress operation) =>
        WriteAsync(workingTree, [CommandOf(operation), "--abort"]);

    // GIT_EDITOR keeps the message git prepared for each commit.
    public Task ContinueAsync(string workingTree, OperationInProgress operation) =>
        WriteAsync(workingTree, [CommandOf(operation), "--continue"]);

    public Task RestoreAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["restore", "--worktree", "--", relativePath]);

    public Task DeleteUntrackedAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["clean", "--force", "--", relativePath]);

    public Task CommitAsync(string workingTree, string message) =>
        WriteAsync(workingTree, ["commit", "--file=-"], standardInput: message);

    // Without a message git writes "WIP on branch: commit subject".
    // Git deletes the stashed untracked files with the pathspec ":/".
    // GIT_LITERAL_PATHSPECS of GitRunner would make that pathspec match nothing and leave the files behind.
    public Task StashAsync(string workingTree, StashRequest request)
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

        return WriteAsync(workingTree, arguments);
    }

    // Without "--index" git restores staged changes as unstaged ones.
    // With it git refuses a stash whose index no longer applies where a plain apply succeeds.
    public Task ApplyStashAsync(string workingTree, int stashIndex) =>
        WriteAsync(workingTree, ["stash", "apply", StashRevision(stashIndex)]);

    public Task PopStashAsync(string workingTree, int stashIndex) =>
        WriteAsync(workingTree, ["stash", "pop", StashRevision(stashIndex)]);

    public Task DropStashAsync(string workingTree, int stashIndex) =>
        WriteAsync(workingTree, ["stash", "drop", StashRevision(stashIndex)]);

    // A status skips a file whose time saved in the index still matches.
    // A status with "--no-optional-locks" never saves new times.
    // "-q" and "--unmerged" keep the refresh from failing on a changed or conflicted file.
    // Branchy runs it on its own and leaves it out of the command log.
    // It tries the index lock once and skips the retries of RunWriteAsync.
    public async Task RefreshIndexAsync(string workingTree)
    {
        try
        {
            await _runner.RunAsync(new GitCommand(workingTree, ["update-index", "-q", "--unmerged", "--refresh"]), CancellationToken.None);
        }
        catch (GitException)
        {
            // Git gives no reason when another git has the index locked.
            // The status read that follows reports a repository that cannot be read.
        }
    }

    // Git refuses to run inside a repository it does not trust yet.
    // It changes the global settings and no repository's command log shows it.
    public Task AddSafeDirectoryAsync(string repositoryPath) =>
        RunWriteAsync(new GitCommand(Path.GetTempPath(), ["config", "--global", "--add", "safe.directory", repositoryPath]), CancellationToken.None);

    // A diff in a partial clone may download the file and gets no timeout.
    private async Task<DiffOutput> ReadDiffAsync(
        RepositoryLocation location,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        params int[] otherSuccessExitCodes)
    {
        var command = new GitCommand(location.WorkingTree, arguments)
        {
            Timeout = location.IsPartialClone ? null : GitRunner.ReadTimeout,
            OutputLimit = DiffOutput.MaxDiffLength,
            SuccessExitCodes = GitRunner.SuccessExitCodesWith(otherSuccessExitCodes)
        };
        var result = await _runner.RunAsync(command, cancellationToken);
        return new DiffOutput(result.StandardOutput, result.IsOverLimit);
    }

    // Before the first commit HEAD has no tree.
    // The staged files are then compared with the empty tree.
    // Git computes its id for the hash of the repository.
    private async Task<string> ReadHeadTreeAsync(string workingTree, CancellationToken cancellationToken)
    {
        var headTree = await _runner.ReadRevisionAsync(workingTree, $"{Repository.HeadRevision}^{{tree}}", cancellationToken);
        if (headTree is not null)
        {
            return headTree;
        }

        var emptyTree = await _runner.ReadOutputAsync(workingTree, ["hash-object", "-t", "tree", "--stdin"], cancellationToken);
        return emptyTree.Trim();
    }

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
                    if (ProgressParser.Parse(line) is { } step)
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
