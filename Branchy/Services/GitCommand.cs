namespace Branchy.Services;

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
