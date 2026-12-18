using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

// A line reads like "Receiving objects:  45% (9/20), 1.20 MiB | 2.00 MiB/s".
public static partial class GitProgressParser
{
    public static GitProgress? Parse(string line)
    {
        var match = ProgressPattern().Match(line);
        return match.Success ? new GitProgress(match.Groups["title"].Value, int.Parse(match.Groups["percent"].Value)) : null;
    }

    [GeneratedRegex(@"^(?:remote: )?(?<title>[A-Za-z][A-Za-z ]*):\s+(?<percent>\d{1,3})%")]
    private static partial Regex ProgressPattern();
}
