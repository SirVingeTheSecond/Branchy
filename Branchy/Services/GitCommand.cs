namespace Branchy.Services;

public record GitCommand(string WorkingDirectory, IReadOnlyList<string> Arguments)
{
    public string? StandardInput { get; init; }

    public TimeSpan? Timeout { get; init; }

    public int? OutputLimit { get; init; }

    public bool IsLogged { get; init; }

    public Action<string>? OnErrorLine { get; init; }

    public IReadOnlySet<int> SuccessExitCodes { get; init; } = new HashSet<int> { GitRunner.SuccessExitCode };
}
