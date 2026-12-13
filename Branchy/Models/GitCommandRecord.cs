namespace Branchy.Models;

/// <summary>
/// A git command that Branchy ran to change a repository and what git printed.
/// </summary>
/// <param name="ExitCode">Null when Branchy stopped the command before git exited.</param>
/// <param name="Output">Standard output followed by standard error, with each progress line in its last state.
/// A stopped command has what git printed before it was stopped.</param>
public sealed record GitCommandRecord(string WorkingDirectory, string CommandLine, DateTimeOffset StartedAt, int? ExitCode, string Output);
