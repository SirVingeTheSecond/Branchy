using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Parses <c>git stash list -z</c> with <see cref="Format"/>.
/// A NUL byte ends each entry and a line feed separates its fields.
/// The subject is last and is always one line.
/// </summary>
public static class GitStashParser
{
    public const string Format = "--format=%H%n%P%n%ct%n%gs";

    private const char EntrySeparator = '\0';
    private const char FieldSeparator = '\n';
    private const char ParentSeparator = ' ';
    private const int FieldCount = 4;

    // Git lists the newest stash first and its position is the N of stash@{N}.
    public static IReadOnlyList<StashEntry> Parse(string stashOutput) =>
        stashOutput
            .Split(EntrySeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(ParseEntry)
            .ToList();

    private static StashEntry ParseEntry(string entry, int index)
    {
        var fields = entry.Split(FieldSeparator);
        if (fields.Length != FieldCount)
        {
            throw new FormatException($"Expected {FieldCount} fields in git stash entry: {entry}");
        }

        var parentIds = fields[1].Split(ParentSeparator, StringSplitOptions.RemoveEmptyEntries);
        var createdAt = DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2]));
        return new StashEntry(index, fields[0], parentIds, createdAt, fields[3]);
    }
}
