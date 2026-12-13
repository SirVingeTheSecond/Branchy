using System.ComponentModel;
using System.Diagnostics;
using System.Text;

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
    /// Runs the command and returns what git printed.
    /// Throws a <see cref="GitException"/> when git exits with a code the command does not expect.
    /// Throws a <see cref="TimeoutException"/> when the command runs longer than its timeout.
    /// </summary>
    public async Task<GitResult> RunAsync(GitCommand command, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (command.Timeout is { } limit)
        {
            timeout.CancelAfter(limit);
        }

        GitResult result;
        try
        {
            result = await StartAsync(command, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"git {NameOf(command)} did not finish within {command.Timeout!.Value.TotalSeconds} seconds.");
        }

        return command.SuccessExitCodes.Contains(result.ExitCode)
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
        var outputTask = ReadAllAsync(process.StandardOutput, onLine: null, cancellationToken);
        var errorTask = ReadAllAsync(process.StandardError, command.OnErrorLine, cancellationToken);

        // Standard input is closed at once when there is nothing to write.
        // Git then sees the end of its input instead of waiting for it.
        if (command.StandardInput is not null)
        {
            await process.StandardInput.WriteAsync(command.StandardInput.AsMemory(), cancellationToken);
        }

        process.StandardInput.Close();

        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            job?.Kill();
            KillIfRunning(process);
            throw;
        }

        return new GitResult(process.ExitCode, await outputTask, await errorTask);
    }

    // Reads the pipe to its end and passes each line to onLine as soon as it is complete.
    // Git rewrites a progress line in place by ending it with a carriage return instead of a line feed.
    // A carriage return therefore ends a line too.
    private static async Task<string> ReadAllAsync(StreamReader reader, Action<string>? onLine, CancellationToken cancellationToken)
    {
        var all = new StringBuilder();
        var line = new StringBuilder();
        var buffer = new char[4096];
        int count;
        while ((count = await reader.ReadAsync(buffer, cancellationToken)) > 0)
        {
            all.Append(buffer, 0, count);
            if (onLine is null)
            {
                continue;
            }

            foreach (var character in buffer.AsSpan(0, count))
            {
                if (character is not ('\r' or '\n'))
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

        if (onLine is not null && line.Length > 0)
        {
            onLine(line.ToString());
        }

        return all.ToString();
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
    /// Gets each line of standard error as soon as git has written it.
    /// </summary>
    public Action<string>? OnErrorLine { get; init; }

    /// <summary>
    /// The exit codes that are a result rather than a failure.
    /// "config --get" exits with 1 when the setting is missing, for example.
    /// </summary>
    public IReadOnlySet<int> SuccessExitCodes { get; init; } = new HashSet<int> { GitRunner.SuccessExitCode };
}

internal sealed record GitResult(int ExitCode, string Output, string Error);
