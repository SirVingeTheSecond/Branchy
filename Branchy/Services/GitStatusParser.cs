using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Parses <c>git status --porcelain=v2 --branch -z</c>.
/// Its entries end in a NUL byte and keep paths unquoted.
/// In the XY field X is the index and Y the working tree.
/// A file changed in both such as <c>MM</c> therefore becomes one staged and one unstaged <see cref="FileChange"/>.
/// </summary>
public static class GitStatusParser
{
    // "-z" ends every entry with a NUL character.
    private const char EntrySeparator = '\0';

    private const string BranchHeadPrefix = "# branch.head ";
    private const string AheadBehindPrefix = "# branch.ab ";
    private const string HeaderPrefix = "# ";
    private const string UntrackedPrefix = "? ";
    private const string OrdinaryChangePrefix = "1 ";
    private const string RenameOrCopyPrefix = "2 ";
    private const string UnmergedPrefix = "u ";
    private const char Unchanged = '.';

    // The number of space separated fields in each kind of entry.
    // The path is the last field.
    private const int OrdinaryChangeFields = 9;
    private const int RenameOrCopyFields = 10;
    private const int UnmergedFields = 11;

    public static RepositoryStatus Parse(string statusOutput)
    {
        var hasBranchHead = false;
        var aheadBy = 0;
        var behindBy = 0;
        var changes = new List<FileChange>();
        var entries = statusOutput.Split(EntrySeparator, StringSplitOptions.RemoveEmptyEntries);

        for (var position = 0; position < entries.Length; position++)
        {
            var entry = entries[position];

            if (entry.StartsWith(BranchHeadPrefix, StringComparison.Ordinal))
            {
                hasBranchHead = true;
            }
            else if (entry.StartsWith(AheadBehindPrefix, StringComparison.Ordinal))
            {
                (aheadBy, behindBy) = ParseAheadBehind(entry[AheadBehindPrefix.Length..]);
            }
            else if (entry.StartsWith(HeaderPrefix, StringComparison.Ordinal))
            {
                continue;
            }
            else if (entry.StartsWith(UntrackedPrefix, StringComparison.Ordinal))
            {
                changes.Add(new FileChange(entry[UntrackedPrefix.Length..], FileChangeKind.Untracked, IsStaged: false));
            }
            else if (entry.StartsWith(OrdinaryChangePrefix, StringComparison.Ordinal))
            {
                changes.AddRange(ParseChange(entry, OrdinaryChangeFields, originalPath: null));
            }
            else if (entry.StartsWith(RenameOrCopyPrefix, StringComparison.Ordinal))
            {
                // The original path of a rename or copy follows as an entry of its own.
                position++;
                changes.AddRange(ParseChange(entry, RenameOrCopyFields, entries[position]));
            }
            else if (entry.StartsWith(UnmergedPrefix, StringComparison.Ordinal))
            {
                changes.Add(ParseConflict(entry));
            }
            else
            {
                throw new FormatException($"Unexpected entry in git status output: {entry}");
            }
        }

        // "--branch" always writes the head.
        // Output without it is not what Branchy asked for and would hide the ahead and behind counts.
        if (!hasBranchHead)
        {
            throw new FormatException("The git status output has no branch.head header.");
        }

        return new RepositoryStatus(new UpstreamCounts(aheadBy, behindBy), changes);
    }

    // The counts read "+<ahead> -<behind>".
    private static (int AheadBy, int BehindBy) ParseAheadBehind(string counts)
    {
        var parts = counts.Split(' ');
        return (int.Parse(parts[0].TrimStart('+')), int.Parse(parts[1].TrimStart('-')));
    }

    private static IEnumerable<FileChange> ParseChange(string entry, int fieldCount, string? originalPath)
    {
        var fields = SplitFields(entry, fieldCount);
        var indexStatus = fields[1][0];
        var workTreeStatus = fields[1][1];
        var path = fields[^1];

        if (indexStatus != Unchanged)
        {
            yield return new FileChange(path, KindOf(indexStatus), IsStaged: true, originalPath);
        }

        if (workTreeStatus != Unchanged)
        {
            yield return new FileChange(path, KindOf(workTreeStatus), IsStaged: false, originalPath);
        }
    }

    private static FileChange ParseConflict(string entry)
    {
        var fields = SplitFields(entry, UnmergedFields);
        var conflict = fields[1] switch
        {
            "UU" => ConflictKind.BothModified,
            "AA" => ConflictKind.BothAdded,
            "DD" => ConflictKind.BothDeleted,
            "AU" => ConflictKind.AddedByUs,
            "UA" => ConflictKind.AddedByThem,
            "DU" => ConflictKind.DeletedByUs,
            "UD" => ConflictKind.DeletedByThem,
            _ => throw new FormatException($"Unknown conflict code in git status entry: {entry}")
        };
        return new FileChange(fields[^1], FileChangeKind.Conflicted, IsStaged: false, Conflict: conflict);
    }

    // A path can contain spaces.
    // The split therefore stops at the field before the path.
    private static string[] SplitFields(string entry, int fieldCount)
    {
        var fields = entry.Split(' ', fieldCount);
        if (fields.Length != fieldCount)
        {
            throw new FormatException($"Expected {fieldCount} fields in git status entry: {entry}");
        }

        return fields;
    }

    // T is a type change such as a file that became a symbolic link.
    // C is a copy.
    private static FileChangeKind KindOf(char status) => status switch
    {
        'M' or 'T' => FileChangeKind.Modified,
        'A' or 'C' => FileChangeKind.Added,
        'D' => FileChangeKind.Deleted,
        'R' => FileChangeKind.Renamed,
        _ => throw new FormatException($"Unknown git status code '{status}'.")
    };
}
