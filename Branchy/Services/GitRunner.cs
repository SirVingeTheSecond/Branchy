using System.Buffers;
using System.Diagnostics;
using System.Text;
using Branchy.Models;
using Branchy.Processes;

namespace Branchy.Services;

public class GitRunner(IReadOnlyDictionary<string, string> askpassVariables)
{
    public const int SuccessExitCode = 0;

    // "rev-parse --verify --quiet" exits with 1 when the revision does not exist, such as HEAD before the first commit.
    private const int MissingObjectExitCode = 1;

    // A command that writes gets no timeout.
    // Pull and push wait for the network and no established git client limits them.
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    private const int ReadBufferLength = 4096;

    private static readonly SearchValues<char> OutputLineEnds = SearchValues.Create("\n");

    // Git ends a progress line on standard error with a carriage return.
    private static readonly SearchValues<char> ErrorLineEnds = SearchValues.Create("\r\n");

    // A git hook or a terminal that starts Branchy can leave these set.
    // Git would then read another repository or index than the one Branchy opened.
    private static readonly string[] InheritedVariablesToRemove = ["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"];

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
        // "C.UTF-8" turns translation off and keeps paths and messages in UTF-8.
        ["LC_ALL"] = "C.UTF-8",
        ["LANGUAGE"] = "en"
    };

    public event Action<CommandLogEntry>? CommandLogged;

    public async Task<string?> ReadRevisionAsync(string workingTree, string revision, CancellationToken cancellationToken)
    {
        var result = await RunReadAsync(workingTree, ["rev-parse", "--verify", "--quiet", revision], cancellationToken, MissingObjectExitCode);
        return result.ExitCode == SuccessExitCode ? result.StandardOutput.Trim() : null;
    }

    public async Task<string> ReadOutputAsync(string workingDirectory, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        (await RunReadAsync(workingDirectory, arguments, cancellationToken)).StandardOutput;

    public Task<GitResult> RunReadAsync(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken,
        params int[] otherSuccessExitCodes) =>
        RunAsync(
            new GitCommand(workingDirectory, arguments)
            {
                Timeout = ReadTimeout,
                SuccessExitCodes = SuccessExitCodesWith(otherSuccessExitCodes)
            },
            cancellationToken);

    public static HashSet<int> SuccessExitCodesWith(int[] otherSuccessExitCodes) => [SuccessExitCode, .. otherSuccessExitCodes];

    public async Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (command.Timeout is { } limit)
        {
            timeout.CancelAfter(limit);
        }

        var startedAt = DateTimeOffset.Now;
        var result = await RunProcessAsync(command, timeout.Token);
        RaiseCommandLogged(command, startedAt, result.ExitCode, result.StandardOutput + result.StandardError);
        if (result.IsOverLimit)
        {
            return result;
        }

        if (result.ExitCode is not { } exitCode)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"git {SubcommandOf(command)} did not finish within {command.Timeout!.Value.TotalSeconds} seconds.");
        }

        return command.SuccessExitCodes.Contains(exitCode)
            ? result
            : throw new GitException(result.StandardError, result.StandardOutput);
    }

    // The git command is the first argument that is no option, such as "status" in "--no-optional-locks status".
    // The value after "-c" is a setting, not the command.
    private static string SubcommandOf(GitCommand command)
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

    private void RaiseCommandLogged(GitCommand command, DateTimeOffset startedAt, int? exitCode, string output)
    {
        if (command.IsLogged)
        {
            CommandLogged?.Invoke(new CommandLogEntry(command.WorkingDirectory, CommandLineOf(command), startedAt, exitCode, LastStateOfEachLine(output)));
        }
    }

    private static string CommandLineOf(GitCommand command) =>
        string.Join(' ', command.Arguments.Select(argument => argument.Length == 0 || argument.Contains(' ') ? $"\"{argument}\"" : argument).Prepend("git"));

    // A terminal shows only the text after the last carriage return of each line.
    public static string LastStateOfEachLine(string output) =>
        string.Join('\n', output.Split('\n').Select(line => line.TrimEnd('\r')).Select(line => line[(line.LastIndexOf('\r') + 1)..]));

    private async Task<GitResult> RunProcessAsync(GitCommand command, CancellationToken cancellationToken)
    {
        // This is a copy of Branchy's own environment.
        var environment = new ProcessStartInfo().Environment;
        foreach (var name in InheritedVariablesToRemove)
        {
            environment.Remove(name);
        }

        foreach (var (name, value) in GitVariables.Concat(askpassVariables))
        {
            environment[name] = value;
        }

        using var process = new ProcessInJob("git", command.Arguments, command.WorkingDirectory, environment);

        // A process that fills a pipe nobody reads blocks forever.
        // Both pipes are read to their end even after a cancellation so that the command log keeps what git printed before it was stopped.
        // Passing the output limit stops the wait for git like a cancellation.
        using var outputLimitReached = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, outputLimitReached.Token);
        var outputTask = command.OnOutputLine is { } onOutputLine
            ? Task.Run(() => ReadOutputPipeLinesAsync(process.StandardOutput, onOutputLine, stop))
            : ReadOutputPipeAsync(process.StandardOutput, command.OutputLimit, outputLimitReached);
        var errorTask = ReadErrorPipeAsync(process.StandardError, command.OnErrorLine);

        int exitCode;
        try
        {
            await WriteInputAsync(process.StandardInput, command.StandardInput, stop.Token);
            exitCode = await process.WaitForExitAsync(stop.Token);

            // A process that git left running can keep the pipes open after git has exited.
            await Task.WhenAll(outputTask, errorTask).WaitAsync(stop.Token);
        }
        catch (OperationCanceledException)
        {
            // Every process that can keep a pipe open is in the job.
            // Ending the job therefore ends both reads.
            process.Kill();
            return new GitResult(ExitCode: null, await outputTask, await errorTask)
            {
                IsOverLimit = outputLimitReached.IsCancellationRequested
            };
        }

        // Git can write its last output and exit before the read passes the limit.
        var output = await outputTask;
        return new GitResult(exitCode, output, await errorTask) { IsOverLimit = outputLimitReached.IsCancellationRequested };
    }

    // Standard input is closed after the input so that git never waits for more.
    private static async Task WriteInputAsync(StreamWriter writer, string? input, CancellationToken cancellationToken)
    {
        try
        {
            if (input is not null)
            {
                await writer.WriteAsync(input.AsMemory(), cancellationToken);
            }

            writer.Close();
        }
        catch (IOException)
        {
            // Git exited or closed its input before it read everything.
            // Its exit code and its error say whether that was a failure.
        }
    }

    private static async Task<string> ReadOutputPipeAsync(StreamReader reader, int? limit, CancellationTokenSource limitReached)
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

    // The thread pool runs onLine so that a caller on the UI thread does not handle every line of a long output.
    // A line ends at a line feed only because a carriage return can be part of a commit subject.
    // A failure of onLine stops git so that git does not block on a pipe nobody reads.
    private static async Task<string> ReadOutputPipeLinesAsync(StreamReader reader, Action<string> onLine, CancellationTokenSource stop)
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

    private static async Task<string> ReadErrorPipeAsync(StreamReader reader, Action<string>? onLine)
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

    private static void PassRest(StringBuilder line, Action<string> onLine)
    {
        if (line.Length > 0)
        {
            onLine(line.ToString());
        }
    }
}
