using System.Text.RegularExpressions;

namespace Branchy.Services;

public enum GitErrorKind
{
    Unknown,
    NotARepository,
    UntrustedRepository,
    IndexLocked,
    Conflict,
    LocalChangesWouldBeOverwritten,
    PushRejected,
    NothingToCommit,
    AuthenticationFailed,
    BranchNotFullyMerged,
    UntrackedFilesInTheWay
}

public partial class GitException : Exception
{
    private const string UnknownError = "Git failed without an error message.";
    private const string ConflictPrefix = "CONFLICT";

    private static readonly string[] SeverityPrefixes = ["fatal:", "error:"];

    // The first matching row wins.
    // Git reports some failures on standard output only.
    private static readonly (GitErrorKind Kind, Regex Pattern)[] Patterns =
    [
        (GitErrorKind.UntrustedRepository, DubiousOwnershipPattern()),
        (GitErrorKind.NotARepository, new Regex("not a git repository")),
        (GitErrorKind.IndexLocked, IndexLockPattern()),
        (GitErrorKind.Conflict, new Regex($"^{ConflictPrefix} ", RegexOptions.Multiline)),
        // Git can report untracked files and local changes together.
        // Both texts contain "would be overwritten by".
        (GitErrorKind.UntrackedFilesInTheWay, UntrackedFilesHeadingPattern()),
        (GitErrorKind.LocalChangesWouldBeOverwritten, new Regex("would be overwritten by (merge|checkout)")),
        // A pull from a remote that fetches every tag prints "[rejected]" for a tag it may not move.
        // Only the two reasons below mean that the remote branch has commits the local one lacks.
        (GitErrorKind.PushRejected, new Regex(@"\[rejected\].*\((fetch first|non-fast-forward)\)")),
        // A stash pop or apply stops when an untracked file of the stash exists in the working tree.
        // The status git prints after it on standard output says "nothing added to commit".
        (GitErrorKind.UntrackedFilesInTheWay, UntrackedFileInTheWayPattern()),
        (GitErrorKind.NothingToCommit, new Regex("nothing to commit|no changes added to commit")),
        (GitErrorKind.AuthenticationFailed, new Regex(@"Authentication failed|could not read Username|Permission denied \(publickey")),
        // Git 2.56 starts the message with "the branch" and older versions with "The branch".
        (GitErrorKind.BranchNotFullyMerged, new Regex("is not fully merged"))
    ];

    public GitException(string standardError, string standardOutput = "")
        : this(KindOf(standardError + "\n" + standardOutput), standardError, standardOutput)
    {
    }

    private GitException(GitErrorKind kind, string standardError, string standardOutput)
        : base(MessageOf(kind, standardError, standardOutput))
    {
        Kind = kind;
        UntrustedRepositoryPath = kind == GitErrorKind.UntrustedRepository
            ? DubiousOwnershipPattern().Match(standardError).Groups[1].Value
            : null;
    }

    public GitErrorKind Kind { get; }

    public string? UntrustedRepositoryPath { get; }

    private static GitErrorKind KindOf(string output)
    {
        foreach (var (kind, pattern) in Patterns)
        {
            if (pattern.IsMatch(output))
            {
                return kind;
            }
        }

        return GitErrorKind.Unknown;
    }

    private static string MessageOf(GitErrorKind kind, string standardError, string standardOutput) => kind switch
    {
        GitErrorKind.NotARepository => "The folder is not inside a git repository.",
        GitErrorKind.UntrustedRepository => "Git does not trust the owner of this repository.",
        GitErrorKind.IndexLocked =>
            $"Another git process is using this repository. If none is running, delete {IndexLockPattern().Match(standardError).Groups[1].Value}.",
        GitErrorKind.Conflict => string.Join('\n', ["Git stopped on a conflict.", .. ConflictLines(standardOutput)]),
        GitErrorKind.LocalChangesWouldBeOverwritten =>
            "Local changes would be overwritten. Commit, stash or discard them first.",
        GitErrorKind.PushRejected => "The remote has commits this branch does not have. Pull first, then push.",
        GitErrorKind.NothingToCommit => "Nothing is staged to commit.",
        GitErrorKind.AuthenticationFailed => "Git could not sign in to the remote.",
        GitErrorKind.BranchNotFullyMerged => "The branch is not fully merged.",
        GitErrorKind.UntrackedFilesInTheWay =>
            $"Untracked files are in the way: {string.Join(", ", UntrackedFilesInTheWay(standardError))}. Move or delete them first.",
        GitErrorKind.Unknown => FirstErrorLine(standardError),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown git error kind.")
    };

    private static IEnumerable<string> ConflictLines(string standardOutput) =>
        LinesOf(standardOutput).Where(line => line.StartsWith(ConflictPrefix, StringComparison.Ordinal));

    // The first character of a listed line is the tab.
    // A file name can start with a space.
    private static IEnumerable<string> UntrackedFilesInTheWay(string standardError)
    {
        var listed = UntrackedFilesHeadingPattern().Matches(standardError)
            .SelectMany(match => match.Groups[1].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .Select(line => line[1..]);
        var named = UntrackedFileInTheWayPattern().Matches(standardError).Select(match => match.Groups[1].Value);
        return listed.Concat(named);
    }

    private static string FirstErrorLine(string standardError)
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

        return errorLines.FirstOrDefault() ?? UnknownError;
    }

    private static List<string> LinesOf(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // The path differs in a linked worktree.
    // Git names it in its message.
    [GeneratedRegex("Unable to create '(.+index\\.lock)'")]
    private static partial Regex IndexLockPattern();

    // A merge and a switch list the files or folders under a heading with a tab before each.
    [GeneratedRegex(@"^error: (?:The following untracked working tree files would be (?:overwritten|removed) by .+|Updating the following directories would lose untracked files in them):\n((?:\t.+\n)+)", RegexOptions.Multiline)]
    private static partial Regex UntrackedFilesHeadingPattern();

    // A stash names each file on a line of its own without an "error:" prefix.
    [GeneratedRegex("^(.+) already exists, no checkout$", RegexOptions.Multiline)]
    private static partial Regex UntrackedFileInTheWayPattern();

    // The path is the root of the working tree that safe.directory has to name.
    [GeneratedRegex("detected dubious ownership in repository at '(.+)'")]
    private static partial Regex DubiousOwnershipPattern();
}
