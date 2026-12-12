using System.Text.RegularExpressions;

namespace Branchy.Services;

public partial class GitException : Exception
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

    public string? UntrustedRepositoryPath { get; }

    private static string MessageOf(string standardError, string standardOutput)
    {
        var errorLines = RowsOf(standardError);
        foreach (var line in errorLines)
        {
            var prefix = SeverityPrefixes.FirstOrDefault(
                severity => line.StartsWith(severity, StringComparison.OrdinalIgnoreCase));
            if (prefix is not null)
            {
                return line[prefix.Length..].TrimStart();
            }
        }

        var conflicts = RowsOf(standardOutput).Where(line => line.StartsWith(ConflictPrefix, StringComparison.Ordinal)).ToList();
        if (conflicts.Count > 0)
        {
            return string.Join('\n', conflicts);
        }

        return errorLines.FirstOrDefault() ?? UnknownError;
    }

    private static List<string> RowsOf(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // Git reports a repository owned by another user with this text and no distinct exit code.
    // The path is the root of the working tree that safe.directory has to name.
    [GeneratedRegex("detected dubious ownership in repository at '(.+)'")]
    private static partial Regex DubiousOwnershipPattern();
}
