namespace Branchy.Services;

public record GitResult(int ExitCode, string StandardOutput, string StandardError);
