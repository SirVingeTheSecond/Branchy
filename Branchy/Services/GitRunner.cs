using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Branchy.Models;

namespace Branchy.Services;

public class GitRunner(IReadOnlyDictionary<string, string> askpassVariables)
{
    public const int SuccessExitCode = 0;

    // A command that writes gets no timeout.
    // Pull and push wait for the network and no established git client limits them.
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OutputWaitAfterKill = TimeSpan.FromSeconds(2);

    private const int ReadBufferLength = 4096;

    private static readonly SearchValues<char> OutputLineEnds = SearchValues.Create("\n");

    // Git ends a progress line on standard error with a carriage return.
    private static readonly SearchValues<char> ErrorLineEnds = SearchValues.Create("\r\n");

    // A git hook or a terminal that starts Branchy can leave these set.
    // Git would then read another repository or index than the one Branchy opened.
    public static readonly string[] InheritedVariablesToRemove = ["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE"];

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

    private static readonly Encoding Utf8WithoutByteOrderMark = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    public event Action<GitCommandRecord>? CommandLogged;

    public async Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (command.Timeout is { } limit)
        {
            timeout.CancelAfter(limit);
        }

        var startedAt = DateTimeOffset.Now;
        var result = await StartAsync(command, timeout.Token);
        RaiseCommandLogged(command, startedAt, result.ExitCode, result.Output + result.Error);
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

    private void RaiseCommandLogged(GitCommand command, DateTimeOffset startedAt, int? exitCode, string output)
    {
        if (command.IsLogged)
        {
            CommandLogged?.Invoke(new GitCommandRecord(command.WorkingDirectory, CommandLineOf(command), startedAt, exitCode, LastStateOfEachLine(output)));
        }
    }

    private static string CommandLineOf(GitCommand command) =>
        string.Join(' ', command.Arguments.Select(argument => argument.Length == 0 || argument.Contains(' ') ? $"\"{argument}\"" : argument).Prepend("git"));

    // A terminal shows only the text after the last carriage return of each line.
    public static string LastStateOfEachLine(string output) =>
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
        // Both pipes are read to their end even after a cancellation so that the command log keeps what git printed before it was stopped.
        // Passing the output limit stops the wait for git like a cancellation.
        using var outputLimitReached = new CancellationTokenSource();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, outputLimitReached.Token);
        var outputTask = command.OnOutputLine is { } onOutputLine
            ? Task.Run(() => ReadOutputLinesAsync(process.StandardOutput, onOutputLine, stop))
            : ReadOutputAsync(process.StandardOutput, command.OutputLimit, outputLimitReached);
        var errorTask = ReadAllAsync(process.StandardError, command.OnErrorLine);

        // Standard input is always closed so that git never waits for it.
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

    // The thread pool runs onLine so that a caller on the UI thread does not handle every line of a long output.
    // A line ends at a line feed only because a carriage return can be part of a commit subject.
    // A failure of onLine stops git so that git does not block on a pipe nobody reads.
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

public record GitCommand(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public string? StandardInput { get; init; }

    public TimeSpan? Timeout { get; init; }

    public int? OutputLimit { get; init; }

    public bool IsLogged { get; init; }

    // Runs on a thread of the thread pool.
    // A command with this handler keeps no output and ignores OutputLimit.
    public Action<string>? OnOutputLine { get; init; }

    public Action<string>? OnErrorLine { get; init; }

    public IReadOnlySet<int> SuccessExitCodes { get; init; } = new HashSet<int> { GitRunner.SuccessExitCode };
}

// ExitCode is null when Branchy stopped git before it exited.
public record GitResult(int? ExitCode, string Output, string Error)
{
    // Output is empty when git printed more than OutputLimit.
    public bool IsOverLimit { get; init; }
}
