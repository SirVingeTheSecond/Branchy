namespace Branchy.Models;

public record GitCommandRecord(string WorkingDirectory, string CommandLine, DateTimeOffset StartedAt, int? ExitCode, string Output);
