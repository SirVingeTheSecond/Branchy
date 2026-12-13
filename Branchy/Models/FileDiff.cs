namespace Branchy.Models;

public enum DiffLineKind
{
    Context,
    Added,
    Removed
}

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

    public static DiffLineKind? KindOf(char prefix) => prefix switch
    {
        Context => DiffLineKind.Context,
        Added => DiffLineKind.Added,
        Removed => DiffLineKind.Removed,
        _ => null
    };
}

public record DiffLine(DiffLineKind Kind, string Text, bool EndsWithoutNewline = false)
{
    public const string NoNewlineMarker = "\\ No newline at end of file";
}

public record DiffHunk(int OldStart, int OldCount, int NewStart, int NewCount, string Heading, IReadOnlyList<DiffLine> Lines)
{
    public string HeaderLine => Heading.Length == 0
        ? $"@@ -{OldStart},{OldCount} +{NewStart},{NewCount} @@"
        : $"@@ -{OldStart},{OldCount} +{NewStart},{NewCount} @@ {Heading}";
}

public enum FileDiffKind
{
    Text,
    Binary,

    Combined,
    Submodule
}

public record FileDiff(string Path, IReadOnlyList<string> HeaderLines, FileDiffKind Kind, IReadOnlyList<DiffHunk> Hunks);
