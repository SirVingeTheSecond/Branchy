using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

public partial class GitCliService : IGitService
{
    // "rev-parse --verify --quiet" exits with 1 when HEAD does not exist yet.
    private const int MissingObjectExitCode = 1;

    // "config --get-regexp" exits with 1 when no setting matches.
    private const int NoMatchingConfigExitCode = 1;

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

    public event Action<CommandLogEntry>? CommandLogged
    {
        add => _runner.CommandLogged += value;
        remove => _runner.CommandLogged -= value;
    }

    // Git runs in the temporary folder because the version does not depend on a repository.
    public async Task<Version> GetVersionAsync()
    {
        var output = await ReadOutputAsync(Path.GetTempPath(), ["--version"], CancellationToken.None);
        var match = VersionPattern().Match(output);
        return match.Success
            ? new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value))
            : throw new FormatException($"Unexpected output of git --version: {output}");
    }

    // Git prints one path per line in the order of the options.
    public async Task<RepositoryLocation> GetLocationAsync(string folder)
    {
        var output = await ReadOutputAsync(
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
        var output = await ReadOutputAsync(
            workingTree,
            ["--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z"],
            cancellationToken);
        return StatusParser.Parse(output);
    }

    // "git branch" would add a line such as "(HEAD detached at 1a2b3c)" for a detached HEAD.
    // "for-each-ref" lists only real branches.
    public async Task<IReadOnlyList<Branch>> GetBranchesAsync(string workingTree, CancellationToken cancellationToken)
    {
        var output = await ReadOutputAsync(
            workingTree,
            ["for-each-ref", .. BranchParser.Arguments],
            cancellationToken);
        return BranchParser.Parse(output);
    }

    // The plumbing commands "diff-files" and "diff-index" ignore the user's diff settings such as diff.noprefix or a diff tool.
    // Porcelain "git diff" would also take the index lock to rewrite file times that are out of date.
    public Task<string> GetUnstagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken) =>
        ReadDiffAsync(location, ["diff-files", "-p", "--", relativePath], cancellationToken);

    public async Task<string> GetStagedDiffAsync(RepositoryLocation location, string relativePath, CancellationToken cancellationToken)
    {
        var headTree = await ReadHeadTreeAsync(location.WorkingTree, cancellationToken);
        return await ReadDiffAsync(location, ["diff-index", "--cached", "-p", headTree, "--", relativePath], cancellationToken);
    }

    // A promisor remote makes the repository a partial clone.
    // Git downloads a missing file from that remote when a diff needs it.
    private async Task<bool> IsPartialCloneAsync(string workingTree)
    {
        var promisors = await RunReadAsync(
            workingTree, ["config", "--get-regexp", @"^remote\..*\.promisor$"], CancellationToken.None, NoMatchingConfigExitCode);
        return promisors.ExitCode == GitRunner.SuccessExitCode;
    }

    // Without "--ff" a pull into a diverged branch fails when the user has not configured pull.rebase.
    // Git prints progress only to a terminal unless "--progress" asks for it.
    public Task PullAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(workingTree, ["pull", "--ff", "--progress"], onProgress, cancellationToken);

    public Task PushAsync(string workingTree, Action<GitProgress> onProgress, CancellationToken cancellationToken) =>
        WriteRemoteAsync(workingTree, ["-c", "push.autoSetupRemote=true", "push", "--progress"], onProgress, cancellationToken);

    // A name that only a remote has creates a local branch that tracks the remote one.
    public Task SwitchAsync(string workingTree, string localBranchName) =>
        WriteAsync(workingTree, ["switch", localBranchName]);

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

    public Task UnstageAllAsync(string workingTree) =>
        WriteAsync(workingTree, ["reset"]);

    public Task RestoreAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["restore", "--worktree", "--", relativePath]);

    public Task DeleteUntrackedAsync(string workingTree, string relativePath) =>
        WriteAsync(workingTree, ["clean", "--force", "--", relativePath]);

    public Task CommitAsync(string workingTree, string message) =>
        WriteAsync(workingTree, ["commit", "--file=-"], standardInput: message);

    // A status skips a file whose time saved in the index still matches.
    // A status with "--no-optional-locks" never saves new times.
    // "-q" and "--unmerged" keep the refresh from failing on a changed or conflicted file.
    // Branchy runs it on its own and leaves it out of the command log.
    // It tries the index lock once and skips the retries of RunWriteAsync.
    // The caller goes ahead without the new times when the lock is taken.
    public Task RefreshIndexAsync(string workingTree) =>
        _runner.RunAsync(new GitCommand(workingTree, ["update-index", "-q", "--refresh"]), CancellationToken.None);

    // Git refuses to run inside a repository it does not trust yet.
    // It changes the global settings and no repository's command log shows it.
    public Task AddSafeDirectoryAsync(string repositoryPath) =>
        RunWriteAsync(new GitCommand(Path.GetTempPath(), ["config", "--global", "--add", "safe.directory", repositoryPath]), CancellationToken.None);

    // A diff in a partial clone may download the file and gets no timeout.
    private async Task<string> ReadDiffAsync(RepositoryLocation location, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var command = new GitCommand(location.WorkingTree, arguments) { Timeout = location.IsPartialClone ? null : GitRunner.ReadTimeout };
        return (await _runner.RunAsync(command, cancellationToken)).StandardOutput;
    }

    // Before the first commit HEAD has no tree.
    // The staged files are then compared with the empty tree, whose id git computes for the repository's hash.
    private async Task<string> ReadHeadTreeAsync(string workingTree, CancellationToken cancellationToken)
    {
        var head = await RunReadAsync(
            workingTree, ["rev-parse", "--verify", "--quiet", "HEAD^{tree}"], cancellationToken, MissingObjectExitCode);
        if (head.ExitCode == GitRunner.SuccessExitCode)
        {
            return head.StandardOutput.Trim();
        }

        var emptyTree = await ReadOutputAsync(workingTree, ["hash-object", "-t", "tree", "--stdin"], cancellationToken);
        return emptyTree.Trim();
    }

    private async Task<string> ReadOutputAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        (await RunReadAsync(workingDirectory, arguments, cancellationToken)).StandardOutput;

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
