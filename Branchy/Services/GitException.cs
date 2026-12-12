using System.Text.RegularExpressions;

namespace Branchy.Services;

/// <summary>
/// A git command that failed.
/// Its message is git's first error line.
/// Git reports a merge conflict on standard output only.
/// The conflict lines are the message then.
/// </summary>
public sealed partial class GitException : Exception
{
    private const string UnknownError = "Git failed without an error message.";

    private const string ConflictPrefix = "CONFLICT";

    private static readonly string[] SeverityPrefixes = ["fatal:", "error:"];

    public GitException(string standardError, string standardOutput = "")
        : base(MessageOf(standardError, standardOutput))
    {
        var dubiousOwnership = DubiousOwnershipPattern().Match(standardError);
        UntrustedRepositoryPath = dubiousOwnership.Success ? dubiousOwnership.Groups[1].Value : null;
    }

    /// <summary>
    /// The root of a repository owned by another user.
    /// Git refuses to work in it until safe.directory names it.
    /// It is null for any other failure.
    /// </summary>
    public string? UntrustedRepositoryPath { get; }

    private static string MessageOf(string standardError, string standardOutput)
    {
        var errorLines = LinesOf(standardError);
        foreach (var line in errorLines)
        {
            var prefix = SeverityPrefixes.FirstOrDefault(
                severity => line.StartsWith(severity, StringComparison.OrdinalIgnoreCase));
            if (prefix is not null)
            {
                return line[prefix.Length..].TrimStart();
            }
        }

        var conflicts = LinesOf(standardOutput).Where(line => line.StartsWith(ConflictPrefix, StringComparison.Ordinal)).ToList();
        if (conflicts.Count > 0)
        {
            return string.Join('\n', conflicts);
        }

        return errorLines.FirstOrDefault() ?? UnknownError;
    }

    private static List<string> LinesOf(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // Git reports a repository owned by another user with this text and no distinct exit code.
    // The path is the root of the working tree that safe.directory has to name.
    [GeneratedRegex("detected dubious ownership in repository at '(.+)'")]
    private static partial Regex DubiousOwnershipPattern();
}
