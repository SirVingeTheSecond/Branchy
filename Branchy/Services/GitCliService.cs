using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// The git commands Branchy runs, each through <see cref="GitRunner"/>.
/// </summary>
public sealed partial class GitCliService : IGitService
{
    // "rev-parse --verify --quiet" exits with 1 when HEAD does not exist yet.
    private const int MissingObjectExitCode = 1;

    // "config --get-regexp" exits with 1 when no setting matches.
    private const int NoMatchingConfigExitCode = 1;

    // Each delay doubles the one before.
    // Six retries from 50 milliseconds wait about three seconds in all.
    private const int LockRetries = 6;
    private static readonly TimeSpan FirstLockRetryDelay = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan[] LockRetryDelays =
        [.. Enumerable.Range(0, LockRetries).Select(retry => FirstLockRetryDelay * (1 << retry))];

    private readonly GitRunner _runner;
    private readonly ConcurrentDictionary<string, Task<bool>> _partialClones = new();

    /// <summary>
    /// Runs git without an askpass program.
    /// Git then asks only through a credential manager with its own window.
    /// </summary>
    public GitCliService()
        : this(new Dictionary<string, string>())
    {
    }

    /// <param name="askpassVariables">The variables of <see cref="AskpassServer.Variables"/>.</param>
    public GitCliService(IReadOnlyDictionary<string, string> askpassVariables)
    {
        _runner = new GitRunner(askpassVariables);
    }

    public event Action<GitCommandRecord>? CommandLogged
    {
        add => _runner.CommandLogged += value;
        remove => _runner.CommandLogged -= value;
    }

    // The version does not depend on a repository.
    // Git therefore runs in the temporary folder.
    public async Task<Version> GetVersionAsync()
    {
        var output = await ReadAsync(Path.GetTempPath(), ["--version"], CancellationToken.None);
        var match = VersionPattern().Match(output);
        return match.Success
            ? new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value), int.Parse(match.Groups[3].Value))
            : throw new FormatException($"Unexpected output of git --version: {output}");
    }

    // Git prints one path per line in the order of the options.
    public async Task<RepositoryFolders> GetFoldersAsync(string folder)
    {
        var output = await ReadAsync(
            folder,
            ["rev-parse", "--path-format=absolute", "--show-toplevel", "--git-dir", "--git-common-dir"],
            CancellationToken.None);
        var paths = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Path.GetFullPath)
            .ToList();
        return new RepositoryFolders(paths[0], paths[1], paths[2]);
    }

    // Branchy reads the status after every change and whenever a file changes.
    // "--no-optional-locks" keeps these reads from taking the index lock that a git command in a terminal needs.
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
            ["for-each-ref", $"--format={GitBranchParser.Format}", "refs/heads", "refs/remotes"],
            cancellationToken);
        return GitBranchParser.Parse(output);
    }

    // The plumbing commands "diff-files" and "diff-index" ignore the user's diff settings such as diff.noprefix or a diff tool.
    // Porcelain "git diff" would also rewrite the index when its cached file times are out of date.
    // That takes the index lock a git command in a terminal may need.
    public Task<string> GetUnstagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken) =>
        ReadDiffAsync(repositoryPath, ["diff-files", "-p", "--", relativePath], cancellationToken);

    public async Task<string> GetStagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken)
    {
        var headTree = await GetHeadTreeAsync(repositoryPath, cancellationToken);
        return await ReadDiffAsync(repositoryPath, ["diff-index", "--cached", "-p", headTree, "--", relativePath], cancellationToken);
    }

    /// <summary>
    /// Whether a remote of the repository is a promisor remote.
    /// A promisor remote makes the repository a partial clone.
    /// Git downloads a missing file from that remote when a diff needs it.
    /// </summary>
    internal async Task<bool> IsPartialCloneAsync(string repositoryPath)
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

    public Task SwitchAsync(string repositoryPath, string localBranchName) =>
        WriteAsync(repositoryPath, ["switch", localBranchName]);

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

    public Task UnstageAllAsync(string repositoryPath) =>
        WriteAsync(repositoryPath, ["reset"]);

    public Task RestoreAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["restore", "--worktree", "--", relativePath]);

    public Task DeleteUntrackedAsync(string repositoryPath, string relativePath) =>
        WriteAsync(repositoryPath, ["clean", "--force", "--", relativePath]);

    public Task CommitAsync(string repositoryPath, string message) =>
        WriteAsync(repositoryPath, ["commit", "--file=-"], standardInput: message);

    // Git saves the time it last checked each file in the index and a status skips a file whose time still matches.
    // A status with "--no-optional-locks" never saves new times.
    // After a build or a checkout in another tool touched many files every status would check them all again.
    // "update-index --refresh" saves the new times and is a write like any other.
    // "-q" keeps it from failing on a file whose content changed.
    // "--unmerged" keeps it from failing on a file with a conflict during a merge.
    // Branchy saves the times on its own and leaves the command out of the command log.
    public Task RefreshIndexAsync(string repositoryPath) =>
        WriteAsync(new GitCommand(repositoryPath, ["update-index", "-q", "--unmerged", "--refresh"]), CancellationToken.None);

    // Git does not trust the repository yet and refuses to run inside it.
    // It therefore runs in the temporary folder.
    // It changes the global settings and no repository's command log shows it.
    public Task AddSafeDirectoryAsync(string repositoryPath) =>
        WriteAsync(new GitCommand(Path.GetTempPath(), ["config", "--global", "--add", "safe.directory", repositoryPath]), CancellationToken.None);

    // A diff in a partial clone may download the file and gets no timeout.
    // Whether the repository is one is asked once per repository.
    private async Task<string> ReadDiffAsync(string repositoryPath, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var isPartialClone = await _partialClones.GetOrAdd(repositoryPath, IsPartialCloneAsync);
        var command = new GitCommand(repositoryPath, arguments) { Timeout = isPartialClone ? null : GitRunner.ReadTimeout };
        return (await _runner.RunAsync(command, cancellationToken)).Output;
    }

    // Before the first commit HEAD has no tree.
    // The staged files are then compared with the empty tree, whose id git computes for the repository's hash.
    private async Task<string> GetHeadTreeAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var head = await RunReadAsync(
            repositoryPath, ["rev-parse", "--verify", "--quiet", "HEAD^{tree}"], cancellationToken, MissingObjectExitCode);
        if (head.ExitCode == GitRunner.SuccessExitCode)
        {
            return head.Output.Trim();
        }

        var emptyTree = await ReadAsync(repositoryPath, ["hash-object", "-t", "tree", "--stdin"], cancellationToken);
        return emptyTree.Trim();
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
                SuccessExitCodes = new HashSet<int>([GitRunner.SuccessExitCode, .. otherSuccessExitCodes])
            },
            cancellationToken);

    private Task WriteAsync(string workingDirectory, IReadOnlyList<string> arguments, string? standardInput = null) =>
        WriteAsync(new GitCommand(workingDirectory, arguments) { StandardInput = standardInput, IsLogged = true }, CancellationToken.None);

    // A cancelled pull can leave the index locked when it is killed while it merges.
    // The next write then names the lock file in its error.
    private Task WriteRemoteAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        Action<GitProgress> onProgress,
        CancellationToken cancellationToken) =>
        WriteAsync(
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
    // Branchy tries again after each delay in LockRetryDelays.
    // Each try is a command of its own in the command log.
    private async Task WriteAsync(GitCommand command, CancellationToken cancellationToken)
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
