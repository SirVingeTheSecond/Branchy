namespace Branchy.Services;

// ExitCode is null when Branchy stopped git before it exited.
public record GitResult(int? ExitCode, string StandardOutput, string StandardError)
{
    // StandardOutput is empty when git printed more than OutputLimit.
    public bool IsOverLimit { get; init; }
}
