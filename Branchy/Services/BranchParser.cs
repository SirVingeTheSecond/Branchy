using Branchy.Models;

namespace Branchy.Services;

// A NUL byte separates the fields because a branch name can contain any other separator such as "|".
public static class BranchParser
{
    public const string LocalRefPrefix = "refs/heads/";
    public const string RemoteRefPrefix = "refs/remotes/";

    // refs/remotes/origin/HEAD points at the remote's default branch and is not a branch itself.
    public const string RemoteHeadSuffix = "/HEAD";

    public static readonly string[] Arguments =
        ["--format=%(refname:short)%00%(HEAD)%00%(refname)%00%(refname:lstrip=3)", "refs/heads", "refs/remotes"];

    private const char FieldSeparator = '\0';
    private const int FieldCount = 4;
    private const string CurrentMarker = "*";

    public static IReadOnlyList<Branch> Parse(string branchOutput)
    {
        return branchOutput
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ParseLine)
            .OfType<Branch>()
            .ToList();
    }

    private static Branch? ParseLine(string line)
    {
        var fields = line.Split(FieldSeparator);
        if (fields.Length != FieldCount)
        {
            throw new FormatException($"Expected {FieldCount} fields in git branch line: {line}");
        }

        var name = fields[0];
        var isCurrent = fields[1] == CurrentMarker;
        var fullName = fields[2];
        var isRemote = fullName.StartsWith(RemoteRefPrefix, StringComparison.Ordinal);

        if (isRemote && fullName.EndsWith(RemoteHeadSuffix, StringComparison.Ordinal))
        {
            return null;
        }

        // "lstrip=3" removes "refs/remotes/origin" from a remote branch.
        // From a local branch it would remove a part of the name.
        // The short name of a local branch is "heads/main" when a tag or a remote branch is also called "main".
        var localName = isRemote ? fields[3] : fullName[LocalRefPrefix.Length..];
        return new Branch(name, localName, isCurrent, isRemote);
    }
}
