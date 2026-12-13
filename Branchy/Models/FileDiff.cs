namespace Branchy.Models;

/// <summary>
/// The first character of a hunk line: a space, a plus or a minus.
/// </summary>
public enum DiffLineKind
{
    Context,
    Added,
    Removed
}

/// <summary>
/// The first character of each kind of hunk line.
/// </summary>
public static class DiffLinePrefix
{
    private const char Context = ' ';
    private const char Added = '+';
    private const char Removed = '-';

    public static char Of(DiffLineKind kind) => kind switch
    {
        DiffLineKind.Context => Context,
        DiffLineKind.Added => Added,
        DiffLineKind.Removed => Removed,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown diff line kind.")
    };

    /// <summary>
    /// Returns null for a character that starts no hunk line.
    /// </summary>
    public static DiffLineKind? KindOf(char prefix) => prefix switch
    {
        Context => DiffLineKind.Context,
        Added => DiffLineKind.Added,
        Removed => DiffLineKind.Removed,
        _ => null
    };
}

/// <param name="Text">The line without its first character and without the line feed.
/// A carriage return at its end is part of the text.</param>
/// <param name="EndsWithoutNewline">Whether git printed "\ No newline at end of file" right after the line.</param>
public sealed record DiffLine(DiffLineKind Kind, string Text, bool EndsWithoutNewline = false)
{
    /// <summary>
    /// The line git prints after a line that ends without a newline.
    /// </summary>
    public const string NoNewlineMarker = "\\ No newline at end of file";
}

/// <summary>
/// One block that starts with a line such as "@@ -12,7 +12,8 @@ Heading".
/// </summary>
public sealed record DiffHunk(int OldStart, int OldCount, int NewStart, int NewCount, string Heading, IReadOnlyList<DiffLine> Lines)
{
    /// <summary>
    /// The line that starts the hunk in a diff.
    /// </summary>
    public string HeaderLine => Heading.Length == 0
        ? $"@@ -{OldStart},{OldCount} +{NewStart},{NewCount} @@"
        : $"@@ -{OldStart},{OldCount} +{NewStart},{NewCount} @@ {Heading}";
}

public enum FileDiffKind
{
    Text,

    /// <summary>
    /// Git printed a "Binary files ... differ" line instead of hunks.
    /// </summary>
    Binary,

    /// <summary>
    /// The diff git prints for an unmerged path.
    /// It starts with "diff --cc".
    /// It is the one line "* Unmerged path" when a side has no version of the path.
    /// Its lines are kept as header lines.
    /// </summary>
    Combined,

    /// <summary>
    /// A mode in the header is 160000.
    /// Git uses that mode for a submodule.
    /// </summary>
    Submodule
}

/// <summary>
/// One file of a diff.
/// Only a <see cref="FileDiffKind.Text"/> diff offers line operations.
/// </summary>
/// <param name="HeaderLines">The lines from "diff --git" up to the first hunk, kept for display.</param>
public sealed record FileDiff(string Path, IReadOnlyList<string> HeaderLines, FileDiffKind Kind, IReadOnlyList<DiffHunk> Hunks);
