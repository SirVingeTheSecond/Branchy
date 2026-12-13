using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Parses one line of <c>git log</c> with <see cref="Format"/> and <c>--decorate=full</c>.
/// A NUL byte separates the fields because a subject or an author name can contain any other separator.
/// A line is one commit because the subject <c>%s</c> has no line feed.
/// </summary>
public static class LogParser
{
    /// <summary>
    /// The full id, the short id, the parent ids, the author time in Unix seconds, the author name, the decorations and the subject.
    /// The ids and the time come first because they never contain a NUL byte.
    /// </summary>
    public const string Format = "tformat:%H%x00%h%x00%P%x00%at%x00%aN%x00%D%x00%s";

    private const char FieldSeparator = '\0';
    private const int FieldCount = 7;
    private const char ParentSeparator = ' ';
    private const string DecorationSeparator = ", ";

    private const string AttachedHeadPrefix = "HEAD -> ";
    private const string DetachedHead = "HEAD";
    private const string TagPrefix = "tag: refs/tags/";
    private const string LocalBranchPrefix = "refs/heads/";
    private const string RemoteBranchPrefix = "refs/remotes/";
    private const string RemoteHeadSuffix = "/HEAD";

    // Git decorates a commit at the boundary of a shallow clone with this word.
    private const string ShallowBoundary = "grafted";

    public static Commit Parse(string line)
    {
        var fields = line.Split(FieldSeparator);
        if (fields.Length != FieldCount)
        {
            throw new FormatException($"Expected {FieldCount} fields in git log line: {line}");
        }

        return new Commit(
            fields[0],
            fields[1],
            fields[2].Split(ParentSeparator, StringSplitOptions.RemoveEmptyEntries),
            fields[4],
            DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[3])),
            fields[6],
            [.. fields[5].Split(DecorationSeparator, StringSplitOptions.RemoveEmptyEntries).Select(LabelOf).OfType<CommitLabel>()]);
    }

    // "HEAD -> refs/heads/main" marks the branch HEAD is on and a lone "HEAD" a detached HEAD.
    // refs/remotes/origin/HEAD points at the remote's default branch and is not a branch itself.
    // The Branches pane leaves it out for the same reason.
    // The shallow boundary is no ref and gets no label either.
    private static CommitLabel? LabelOf(string decoration)
    {
        if (decoration == ShallowBoundary)
        {
            return null;
        }

        if (decoration == DetachedHead)
        {
            return new CommitLabel(DetachedHead, CommitLabelKind.DetachedHead, IsHead: true);
        }

        if (decoration.StartsWith(AttachedHeadPrefix, StringComparison.Ordinal))
        {
            var branch = decoration[AttachedHeadPrefix.Length..];
            return branch.StartsWith(LocalBranchPrefix, StringComparison.Ordinal)
                ? new CommitLabel(branch[LocalBranchPrefix.Length..], CommitLabelKind.LocalBranch, IsHead: true)
                : throw UnexpectedDecoration(decoration);
        }

        if (decoration.StartsWith(TagPrefix, StringComparison.Ordinal))
        {
            return new CommitLabel(decoration[TagPrefix.Length..], CommitLabelKind.Tag, IsHead: false);
        }

        if (decoration.StartsWith(LocalBranchPrefix, StringComparison.Ordinal))
        {
            return new CommitLabel(decoration[LocalBranchPrefix.Length..], CommitLabelKind.LocalBranch, IsHead: false);
        }

        if (decoration.StartsWith(RemoteBranchPrefix, StringComparison.Ordinal))
        {
            return decoration.EndsWith(RemoteHeadSuffix, StringComparison.Ordinal)
                ? null
                : new CommitLabel(decoration[RemoteBranchPrefix.Length..], CommitLabelKind.RemoteBranch, IsHead: false);
        }

        throw UnexpectedDecoration(decoration);
    }

    // The log asks only for HEAD, branches and tags.
    // Any other decoration means the options and this parser disagree.
    private static FormatException UnexpectedDecoration(string decoration) =>
        new($"Unexpected decoration in git log: {decoration}");
}
