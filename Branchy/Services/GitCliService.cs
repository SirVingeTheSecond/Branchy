using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Runs the git executable on the PATH in one process per call.
/// The environment of each process keeps git from waiting for input nobody can give.
/// </summary>
public sealed partial class GitCliService : IGitService
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    // Hunk staging will apply these diffs as patches.
    // A patch needs the "a/" and "b/" prefixes.
    private static readonly string[] DiffPrefixes = ["--src-prefix=a/", "--dst-prefix=b/"];

    // "rev-parse --verify --quiet" exits with 1 when HEAD does not exist yet.
    private const int MissingObjectExitCode = 1;

    // "config --get-regexp" exits with 1 when no setting matches.
    private const int NoMatchingConfigExitCode = 1;

    private readonly ConcurrentDictionary<string, Task<bool>> _partialClones = new();

    private static readonly Encoding Utf8WithoutByteOrderMark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    // A git hook or a terminal that starts Branchy can leave these set.
    // Git would then read another repository or index than the one Branchy opened.
    internal static readonly string[] InheritedVariablesToRemove = ["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"];

    private static readonly IReadOnlyDictionary<string, string> Environment = new Dictionary<string, string>
    {
        // Git fails instead of asking for a user name or password in a terminal Branchy does not show.
        // A credential manager with its own window still works.
        ["GIT_TERMINAL_PROMPT"] = "0",

        // A pull that merges takes git's default message instead of opening an editor.
        ["GIT_EDITOR"] = "true",

        // Paths are file names, never patterns such as "*.cs".
        ["GIT_LITERAL_PATHSPECS"] = "1",

        // Branchy recognizes some failures by git's English text.
        // A translated git would hide them.
        // "C.UTF-8" turns translation off and keeps paths and messages in UTF-8.
        ["LC_ALL"] = "C.UTF-8",
        ["LANGUAGE"] = "en"
    };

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

    public async Task<string> GetRepositoryRootAsync(string folder)
    {
        var output = await ReadAsync(folder, ["rev-parse", "--show-toplevel"], CancellationToken.None);
        return Path.GetFullPath(output.Trim());
    }

    // Branchy reads the status after every change and whenever a file changes.
    // "--no-optional-locks" keeps these reads from taking the index lock that a git command in a terminal needs.
    public async Task<RepositoryStatus> GetStatusAsync(string repositoryPath)
    {
        var output = await ReadAsync(
            repositoryPath,
            ["--no-optional-locks", "status", "--porcelain=v2", "--branch", "--untracked-files=all", "-z"],
            CancellationToken.None);
        return GitStatusParser.Parse(output);
    }

    // "git branch" would add a line such as "(HEAD detached at 1a2b3c)" for a detached HEAD.
    // "for-each-ref" lists only real branches.
    public async Task<IReadOnlyList<Branch>> GetBranchesAsync(string repositoryPath)
    {
        var output = await ReadAsync(
            repositoryPath,
            ["for-each-ref", $"--format={GitBranchParser.Format}", "refs/heads", "refs/remotes"],
            CancellationToken.None);
        return GitBranchParser.Parse(output);
    }

    // The plumbing commands "diff-files" and "diff-index" ignore the user's diff settings such as diff.noprefix or a diff tool.
    // Porcelain "git diff" would also rewrite the index when its cached file times are out of date.
    // That takes the index lock a git command in a terminal may need.
    public async Task<string> GetUnstagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken) =>
        await ReadAsync(
            repositoryPath,
            ["diff-files", "-p", .. DiffPrefixes, "--", relativePath],
            cancellationToken,
            timeout: await DiffTimeoutAsync(repositoryPath));

    public async Task<string> GetStagedDiffAsync(string repositoryPath, string relativePath, CancellationToken cancellationToken)
    {
        var headTree = await GetHeadTreeAsync(repositoryPath, cancellationToken);
        return await ReadAsync(
            repositoryPath,
            ["diff-index", "--cached", "-p", .. DiffPrefixes, headTree, "--", relativePath],
            cancellationToken,
            timeout: await DiffTimeoutAsync(repositoryPath));
    }

    /// <summary>
    /// Whether a remote of the repository is a promisor remote.
    /// A promisor remote makes the repository a partial clone.
    /// Git downloads a missing file from that remote when a diff needs it.
    /// </summary>
    internal async Task<bool> IsPartialCloneAsync(string repositoryPath)
    {
        var promisors = await WithReadTimeoutAsync(
            "config",
            ReadTimeout,
            token => StartAsync(repositoryPath, ["config", "--get-regexp", @"^remote\..*\.promisor$"], standardInput: null, token),
            CancellationToken.None);
        return promisors.ExitCode switch
        {
            0 => true,
            NoMatchingConfigExitCode => false,
            _ => throw new GitException(promisors.Error, promisors.Output)
        };
    }

    // Without "--ff" a pull into a diverged branch fails when the user has not configured pull.rebase.
    public Task PullAsync(string repositoryPath) =>
        RunAsync(repositoryPath, ["pull", "--ff"]);

    public Task PushAsync(string repositoryPath) =>
        RunAsync(repositoryPath, ["-c", "push.autoSetupRemote=true", "push"]);

    public Task SwitchAsync(string repositoryPath, string localBranchName) =>
        RunAsync(repositoryPath, ["switch", localBranchName]);

    public Task StageAsync(string repositoryPath, string relativePath) =>
        RunAsync(repositoryPath, ["add", "--", relativePath]);

    // "restore --staged" needs a HEAD to restore the index from and fails before the first commit.
    // The paths go through standard input because Windows limits a command line to about 32,000 characters.
    public Task UnstageAsync(string repositoryPath, IReadOnlyList<string> relativePaths) =>
        RunAsync(
            repositoryPath,
            ["reset", "--pathspec-from-file=-", "--pathspec-file-nul"],
            standardInput: string.Join('\0', relativePaths));

    public Task StageAllAsync(string repositoryPath) =>
        RunAsync(repositoryPath, ["add", "--all"]);

    public Task UnstageAllAsync(string repositoryPath) =>
        RunAsync(repositoryPath, ["reset"]);

    public Task RestoreAsync(string repositoryPath, string relativePath) =>
        RunAsync(repositoryPath, ["restore", "--worktree", "--", relativePath]);

    public Task DeleteUntrackedAsync(string repositoryPath, string relativePath) =>
        RunAsync(repositoryPath, ["clean", "--force", "--", relativePath]);

    public Task CommitAsync(string repositoryPath, string message) =>
        RunAsync(repositoryPath, ["commit", "--file=-"], standardInput: message);

    // Git does not trust the repository yet and refuses to run inside it.
    // It therefore runs in the temporary folder.
    public Task AddSafeDirectoryAsync(string repositoryPath) =>
        RunAsync(Path.GetTempPath(), ["config", "--global", "--add", "safe.directory", repositoryPath]);

    // A diff in a partial clone may download the file and gets no timeout.
    // The answer is asked once per repository.
    private async Task<TimeSpan> DiffTimeoutAsync(string repositoryPath) =>
        await _partialClones.GetOrAdd(repositoryPath, IsPartialCloneAsync) ? Timeout.InfiniteTimeSpan : ReadTimeout;

    // Before the first commit HEAD has no tree.
    // The staged files are then compared with the empty tree, whose id git computes for the repository's hash.
    private static async Task<string> GetHeadTreeAsync(string repositoryPath, CancellationToken cancellationToken)
    {
        var head = await WithReadTimeoutAsync(
            "rev-parse",
            ReadTimeout,
            token => StartAsync(repositoryPath, ["rev-parse", "--verify", "--quiet", "HEAD^{tree}"], standardInput: null, token),
            cancellationToken);
        if (head.ExitCode == 0)
        {
            return head.Output.Trim();
        }

        if (head.ExitCode != MissingObjectExitCode)
        {
            throw new GitException(head.Error, head.Output);
        }

        var emptyTree = await ReadAsync(repositoryPath, ["hash-object", "-t", "tree", "--stdin"], cancellationToken);
        return emptyTree.Trim();
    }

    /// <summary>
    /// Runs a git command that only reads and stops it after <see cref="ReadTimeout"/>.
    /// A command that writes gets no timeout.
    /// Pull and push wait for the network and no established git client limits them.
    /// </summary>
    private static Task<string> ReadAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        string? standardInput = null,
        TimeSpan? timeout = null) =>
        WithReadTimeoutAsync(
            arguments[0],
            timeout ?? ReadTimeout,
            token => RunAsync(workingDirectory, arguments, standardInput, token),
            cancellationToken);

    private static async Task<T> WithReadTimeoutAsync<T>(
        string command,
        TimeSpan timeout,
        Func<CancellationToken, Task<T>> read,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        try
        {
            return await read(timeoutSource.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"git {command} did not finish within {timeout.TotalSeconds} seconds.");
        }
    }

    /// <summary>
    /// Runs git and returns its standard output.
    /// Throws a <see cref="GitException"/> when git exits with an error.
    /// </summary>
    private static async Task<string> RunAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        string? standardInput = null,
        CancellationToken cancellationToken = default)
    {
        var result = await StartAsync(workingDirectory, arguments, standardInput, cancellationToken);
        return result.ExitCode == 0 ? result.Output : throw new GitException(result.Error, result.Output);
    }

    private static async Task<GitResult> StartAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        string? standardInput,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8WithoutByteOrderMark,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var name in InheritedVariablesToRemove)
        {
            startInfo.Environment.Remove(name);
        }

        foreach (var (name, value) in Environment)
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Git did not start.");

        // A process that fills a pipe nobody reads blocks forever.
        // Both pipes are therefore read from the start.
        var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

        // Standard input is closed at once when there is nothing to write.
        // Git then sees the end of its input instead of waiting for it.
        if (standardInput is not null)
        {
            await process.StandardInput.WriteAsync(standardInput.AsMemory(), cancellationToken);
        }

        process.StandardInput.Close();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            KillIfRunning(process);
            throw;
        }

        return new GitResult(process.ExitCode, await outputTask, await errorTask);
    }

    private static void KillIfRunning(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            // The process exited between the cancellation and the kill.
        }
    }

    [GeneratedRegex(@"(\d+)\.(\d+)\.(\d+)")]
    private static partial Regex VersionPattern();

    private sealed record GitResult(int ExitCode, string Output, string Error);
}
