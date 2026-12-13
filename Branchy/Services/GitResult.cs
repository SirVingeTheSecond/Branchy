namespace Branchy.Services;

// ExitCode is null when Branchy stopped git before it exited.
public record GitResult(int? ExitCode, string StandardOutput, string StandardError);
