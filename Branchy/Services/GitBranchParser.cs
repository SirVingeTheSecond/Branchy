using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Parses <c>git for-each-ref</c> with <see cref="Arguments"/>.
/// Each line has the short name, the current marker, the full name, the name without the remote and the commit id.
/// A NUL byte separates them because a branch name can contain any other separator such as "|".
/// </summary>
public static class GitBranchParser
{
    public const string LocalRefPrefix = "refs/heads/";
    public const string RemoteRefPrefix = "refs/remotes/";

    // refs/remotes/origin/HEAD points at the remote's default branch and is not a branch itself.
    public const string RemoteHeadSuffix = "/HEAD";

    public static readonly string[] Arguments =
        ["--format=%(refname:short)%00%(HEAD)%00%(refname)%00%(refname:lstrip=3)%00%(objectname)", "refs/heads", "refs/remotes"];

    private const char FieldSeparator = '\0';
    private const int FieldCount = 5;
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
        var commitId = fields[4];
        var isRemote = fullName.StartsWith(RemoteRefPrefix, StringComparison.Ordinal);

        if (isRemote && fullName.EndsWith(RemoteHeadSuffix, StringComparison.Ordinal))
        {
            return null;
        }

        // The short name of a local branch is "heads/main" when a tag or a remote branch is also called "main".
        if (!isRemote)
        {
            return new Branch(name, fullName[LocalRefPrefix.Length..], isCurrent, fullName, RemoteName: null, commitId);
        }

        // "lstrip=3" removes "refs/remotes/origin" from a remote branch.
        // It assumes a remote name without a slash.
        // The remote name is then the part between the prefix and the local name.
        // git-svn can make a ref such as "refs/remotes/git-svn" without a remote name.
        // It names no branch of a remote that Branchy could switch to or delete.
        var localName = fields[3];
        if (localName.Length == 0)
        {
            return null;
        }

        var remoteName = fullName[RemoteRefPrefix.Length..^(localName.Length + 1)];
        return new Branch(name, localName, isCurrent, fullName, remoteName, commitId);
    }
}
