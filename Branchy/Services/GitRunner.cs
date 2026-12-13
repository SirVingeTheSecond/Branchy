using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Starts every git process Branchy runs.
/// The environment of each process keeps git from waiting for input nobody can give.
/// </summary>
/// <param name="askpassVariables">The variables that make git ask for credentials through Branchy, or none.</param>
internal sealed class GitRunner(IReadOnlyDictionary<string, string> askpassVariables)
{
    public const int SuccessExitCode = 0;

    /// <summary>
    /// How long a command that only reads may run.
    /// A command that writes gets no timeout.
    /// Pull and push wait for the network and no established git client limits them.
    /// </summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OutputWaitAfterKill = TimeSpan.FromSeconds(2);

    private const int ReadBufferLength = 4096;

    private static readonly SearchValues<char> OutputLineEnds = SearchValues.Create("\n");

    // Git rewrites a progress line on standard error in place by ending it with a carriage return instead of a line feed.
    // A carriage return therefore ends a line there too.
    private static readonly SearchValues<char> ErrorLineEnds = SearchValues.Create("\r\n");

    // A git hook or a terminal that starts Branchy can leave these set.
    // Git would then read another repository or index than the one Branchy opened.
    internal static readonly string[] InheritedVariablesToRemove = ["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"];

    private static readonly IReadOnlyDictionary<string, string> GitVariables = new Dictionary<string, string>
    {
        // Without an askpass program git fails instead of asking in a terminal Branchy does not show.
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

    private static readonly Encoding Utf8WithoutByteOrderMark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    /// <summary>
    /// Raised after each command that <see cref="GitCommand.IsLogged"/> marks, on the thread that awaited <see cref="RunAsync"/>.
    /// </summary>
    public event Action<GitCommandRecord>? CommandLogged;

    /// <summary>
    /// Runs the command and returns what git printed.
    /// Throws a <see cref="GitException"/> when git exits with a code the command does not expect.
    /// Throws a <see cref="TimeoutException"/> when the command runs longer than its timeout.
    /// Throws an <see cref="OperationCanceledException"/> when the cancellation stops it.
    /// Returns a result marked <see cref="GitResult.IsOverLimit"/> without throwing when git printed more than <see cref="GitCommand.OutputLimit"/>.
    /// </summary>
    public async Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (command.Timeout is { } limit)
        {
            timeout.CancelAfter(limit);
        }

        var startedAt = DateTimeOffset.Now;
        var result = await StartAsync(command, timeout.Token);
        Log(command, startedAt, result.ExitCode, result.Output + result.Error);
        if (result.IsOverLimit)
        {
            return result;
        }

        if (result.ExitCode is not { } exitCode)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"git {NameOf(command)} did not finish within {command.Timeout!.Value.TotalSeconds} seconds.");
        }

        return command.SuccessExitCodes.Contains(exitCode)
            ? result
            : throw new GitException(result.Error, result.Output);
    }

    // The git command is the first argument that is no option, such as "status" in "--no-optional-locks status".
    // The value after "-c" is a setting, not the command.
    private static string NameOf(GitCommand command)
    {
        var arguments = command.Arguments;
        for (var index = 0; index < arguments.Count; index++)
        {
            if (arguments[index] == "-c")
            {
                index++;
            }
            else if (!arguments[index].StartsWith('-'))
            {
                return arguments[index];
            }
        }

        return arguments[0];
    }

    private void Log(GitCommand command, DateTimeOffset startedAt, int? exitCode, string output)
    {
        if (command.IsLogged)
        {
            CommandLogged?.Invoke(new GitCommandRecord(command.WorkingDirectory, CommandLineOf(command), startedAt, exitCode, LastStateOfEachLine(output)));
        }
    }

    // An argument with a space or no text at all is quoted so that the arguments stay apart.
    private static string CommandLineOf(GitCommand command) =>
        string.Join(' ', command.Arguments.Select(argument => argument.Length == 0 || argument.Contains(' ') ? $"\"{argument}\"" : argument).Prepend("git"));

    // Git rewrites a progress line in place by ending it with a carriage return.
    // A terminal shows only the text after the last carriage return of each line.
    internal static string LastStateOfEachLine(string output) =>
        string.Join('\n', output.Split('\n').Select(line => line.TrimEnd('\r')).Select(line => line[(line.LastIndexOf('\r') + 1)..]));

    private async Task<GitResult> StartAsync(GitCommand command, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = command.WorkingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8WithoutByteOrderMark,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in command.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var name in InheritedVariablesToRemove)
        {
            startInfo.Environment.Remove(name);
        }

        foreach (var (name, value) in GitVariables.Concat(askpassVariables))
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Git did not start.");
        using var job = ProcessJob.TryCreate(process);

        // A process that fills a pipe nobody reads blocks forever.
        // Both pipes are therefore read from the start.
        // They are read to their end even after a cancellation so that the command log keeps what git printed before it was stopped.
        // Passing the output limit stops the wait for git like a cancellation.
        using var outputLimitReached = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, outputLimitReached.Token);
        var outputTask = command.OnOutputLine is { } onOutputLine
            ? Task.Run(() => ReadOutputLinesAsync(process.StandardOutput, onOutputLine, stop))
            : ReadOutputAsync(process.StandardOutput, command.OutputLimit, outputLimitReached);
        var errorTask = ReadAllAsync(process.StandardError, command.OnErrorLine);

        // Standard input is closed at once when there is nothing to write.
        // Git then sees the end of its input instead of waiting for it.
        if (command.StandardInput is not null)
        {
            await process.StandardInput.WriteAsync(command.StandardInput.AsMemory(), cancellationToken);
        }

        process.StandardInput.Close();

        try
        {
            await process.WaitForExitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            job?.Kill();
            KillIfRunning(process);
            return new GitResult(ExitCode: null, await ReadAfterKillAsync(outputTask), await ReadAfterKillAsync(errorTask))
            {
                IsOverLimit = outputLimitReached.IsCancellationRequested
            };
        }

        // Git can write its last output and exit before the read passes the limit.
        var output = await outputTask;
        return new GitResult(process.ExitCode, output, await errorTask) { IsOverLimit = outputLimitReached.IsCancellationRequested };
    }

    // Killing git closes its pipes and ends the reads.
    // A process that git started outside the job can keep a pipe open.
    // The output then stays unknown instead of blocking the cancellation.
    private static async Task<string> ReadAfterKillAsync(Task<string> read)
    {
        try
        {
            return await read.WaitAsync(OutputWaitAfterKill);
        }
        catch (TimeoutException)
        {
            return string.Empty;
        }
    }

    // Reads standard output to its end or until it passes the limit.
    // Past the limit it keeps nothing and signals the source so that git is killed.
    private static async Task<string> ReadOutputAsync(StreamReader reader, int? limit, CancellationTokenSource limitReached)
    {
        var all = new StringBuilder();
        var buffer = new char[ReadBufferLength];
        int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        {
            all.Append(buffer, 0, count);
            if (all.Length > limit)
            {
                await limitReached.CancelAsync();
                return string.Empty;
            }
        }

        return all.ToString();
    }

    // Passes each line of standard output to onLine on the thread pool and keeps nothing.
    // A caller on the UI thread then does not run the handler for every line of a long output.
    // A line ends at a line feed only because a carriage return can be part of what git prints, such as a commit subject.
    // A failure of onLine stops git.
    // Git would otherwise block on a pipe nobody reads.
    private static async Task<string> ReadOutputLinesAsync(StreamReader reader, Action<string> onLine, CancellationTokenSource stop)
    {
        var line = new StringBuilder();
        var buffer = new char[ReadBufferLength];
        int count;
        try
        {
            while ((count = await reader.ReadAsync(buffer)) > 0)
            {
                SplitLines(buffer.AsSpan(0, count), OutputLineEnds, line, onLine);
            }

            PassRest(line, onLine);
        }
        catch
        {
            await stop.CancelAsync();
            throw;
        }

        return string.Empty;
    }

    private static async Task<string> ReadAllAsync(StreamReader reader, Action<string>? onLine)
    {
        var all = new StringBuilder();
        var line = new StringBuilder();
        var buffer = new char[ReadBufferLength];
        int count;
        while ((count = await reader.ReadAsync(buffer)) > 0)
        {
            all.Append(buffer, 0, count);
            if (onLine is not null)
            {
                SplitLines(buffer.AsSpan(0, count), ErrorLineEnds, line, onLine);
            }
        }

        if (onLine is not null)
        {
            PassRest(line, onLine);
        }

        return all.ToString();
    }

    // Appends the characters to the line and passes the line to onLine at each line end.
    // An empty line is not passed.
    private static void SplitLines(ReadOnlySpan<char> characters, SearchValues<char> lineEnds, StringBuilder line, Action<string> onLine)
    {
        foreach (var character in characters)
        {
            if (!lineEnds.Contains(character))
            {
                line.Append(character);
            }
            else if (line.Length > 0)
            {
                onLine(line.ToString());
                line.Clear();
            }
        }
    }

    // The last line of a pipe can end without a line end.
    private static void PassRest(StringBuilder line, Action<string> onLine)
    {
        if (line.Length > 0)
        {
            onLine(line.ToString());
        }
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
}

/// <summary>
/// One git call.
/// A command without a <see cref="Timeout"/> runs until git exits.
/// </summary>
internal sealed record GitCommand(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public string? StandardInput { get; init; }

    public TimeSpan? Timeout { get; init; }

    /// <summary>
    /// The most characters of standard output the command keeps.
    /// Null keeps all of it.
    /// </summary>
    public int? OutputLimit { get; init; }

    /// <summary>
    /// Whether the command appears in the command log.
    /// Branchy sets it on the commands that change a repository for the user.
    /// </summary>
    public bool IsLogged { get; init; }

    /// <summary>
    /// Gets each line of standard output as soon as git has written it, on a thread of the thread pool.
    /// A command with this handler keeps no output and ignores <see cref="OutputLimit"/>.
    /// </summary>
    public Action<string>? OnOutputLine { get; init; }

    /// <summary>
    /// Gets each line of standard error as soon as git has written it.
    /// </summary>
    public Action<string>? OnErrorLine { get; init; }

    /// <summary>
    /// The exit codes that are a result rather than a failure.
    /// "config --get" exits with 1 when the setting is missing, for example.
    /// </summary>
    public IReadOnlySet<int> SuccessExitCodes { get; init; } = new HashSet<int> { GitRunner.SuccessExitCode };
}

/// <param name="ExitCode">Null when Branchy stopped git before it exited.</param>
internal sealed record GitResult(int? ExitCode, string Output, string Error)
{
    /// <summary>
    /// Whether git printed more than <see cref="GitCommand.OutputLimit"/> and was stopped.
    /// <see cref="Output"/> is then empty.
    /// </summary>
    public bool IsOverLimit { get; init; }
}
