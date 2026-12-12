using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Reads the progress lines git prints to standard error during pull and push.
/// A line reads like "Receiving objects:  45% (9/20), 1.20 MiB | 2.00 MiB/s".
/// Steps the remote side reports start with "remote: ".
/// </summary>
public static partial class GitProgressParser
{
    /// <summary>
    /// Returns the step of the line, or null when the line is no progress line.
    /// </summary>
    public static GitProgress? Parse(string line)
    {
        var match = ProgressPattern().Match(line);
        return match.Success ? new GitProgress(match.Groups["title"].Value, int.Parse(match.Groups["percent"].Value)) : null;
    }

    [GeneratedRegex(@"^(?:remote: )?(?<title>[A-Za-z][A-Za-z ]*):\s+(?<percent>\d{1,3})%")]
    private static partial Regex ProgressPattern();
}
