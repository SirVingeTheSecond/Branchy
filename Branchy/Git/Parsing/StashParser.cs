using Branchy.Models;

namespace Branchy.Git.Parsing;

// A line feed can separate the fields because the subject is last and is always one line.
public static class StashParser
{
    public const string FormatOption = "--format=%H%n%P%n%ct%n%gs";

    private const char EntrySeparator = '\0';
    private const char FieldSeparator = '\n';
    private const char ParentSeparator = ' ';
    private const int FieldCount = 4;

    // Git lists the newest stash first and its position is the N of stash@{N}.
    public static IReadOnlyList<Stash> Parse(string stashOutput) =>
        stashOutput
            .Split(EntrySeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(ParseEntry)
            .ToList();

    private static Stash ParseEntry(string entry, int index)
    {
        var fields = entry.Split(FieldSeparator);
        if (fields.Length != FieldCount)
        {
            throw new FormatException($"Expected {FieldCount} fields in git stash entry: {entry}");
        }

        var parentIds = fields[1].Split(ParentSeparator, StringSplitOptions.RemoveEmptyEntries);
        var createdAt = DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2]));
        return new Stash(index, fields[0], parentIds, createdAt, fields[3]);
    }
}
