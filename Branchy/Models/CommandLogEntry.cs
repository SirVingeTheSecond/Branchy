namespace Branchy.Models;

public record CommandLogEntry(string WorkingDirectory, string CommandLine, DateTimeOffset StartedAt, int? ExitCode, string Output);
