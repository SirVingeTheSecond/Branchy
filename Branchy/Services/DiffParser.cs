using System.Text.RegularExpressions;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Reads the patch format of git's diff commands into files, hunks and lines.
/// It splits lines on the line feed only.
/// A carriage return at the end of a line therefore stays in its text.
/// It throws a <see cref="FormatException"/> that names the file and the line when a hunk's lines do not match its header counts or an unknown line appears.
/// </summary>
public static partial class DiffParser
{
    private const string FileStart = "diff --git ";
    private const string HunkStart = "@@ ";
    private const string OldNamePrefix = "--- ";
    private const string NewNamePrefix = "+++ ";

    // Git reads this name as no file on every platform.
    public const string NoFile = "/dev/null";

    private const string BinaryStart = "Binary files ";
    private const string BinaryEnd = " differ";
    private const string SubmoduleMode = " 160000";
    private const string IndexPrefix = "index ";
    private const string ModeWord = "mode ";
    // Git prints only "* Unmerged path <path>" for an unmerged path that one side has no version of.
    private static readonly string[] CombinedStarts = ["diff --cc ", "diff --combined ", "* Unmerged path "];

    // Every path in a header starts with "a/" or "b/".
    private const int PathPrefixLength = 2;

    // Between the two paths of "diff --git a/<path> b/<path>".
    private const string PathSeparator = " b/";

    // Git adds a tab after a name in a "---" or "+++" line when the name has a space.
    private const char NameEnd = '\t';

    private const char NoNewlinePrefix = '\\';

    public static IReadOnlyList<FileDiff> Parse(string text)
    {
        var lines = new LineCursor(text);
        var files = new List<FileDiff>();
        while (!lines.IsAtEnd)
        {
            if (!IsFileStart(lines.Current))
            {
                throw new FormatException($"Line {lines.Number} of the diff is not the start of a file: {lines.Current}");
            }

            files.Add(ReadFile(lines));
        }

        return files;
    }

    private static bool IsFileStart(string line) =>
        line.StartsWith(FileStart, StringComparison.Ordinal) || IsCombinedStart(line);

    private static bool IsCombinedStart(string line) =>
        CombinedStarts.Any(start => line.StartsWith(start, StringComparison.Ordinal));

    private static bool IsHunkStart(string line) => line.StartsWith(HunkStart, StringComparison.Ordinal);

    // A combined diff has hunks of another format and is kept whole as header lines.
    private static FileDiff ReadFile(LineCursor lines)
    {
        var isCombined = IsCombinedStart(lines.Current);
        var headerLines = new List<string> { lines.Take() };
        while (!lines.IsAtEnd && !IsFileStart(lines.Current) && (isCombined || !IsHunkStart(lines.Current)))
        {
            headerLines.Add(lines.Take());
        }

        var path = PathOf(headerLines);
        var hunks = new List<DiffHunk>();
        while (!lines.IsAtEnd && IsHunkStart(lines.Current))
        {
            hunks.Add(ReadHunk(lines, path));
        }

        if (!lines.IsAtEnd && !IsFileStart(lines.Current))
        {
            throw UnknownLine(lines, path);
        }

        return new FileDiff(path, headerLines, FileKindOf(headerLines), hunks);
    }

    private static FileDiffKind FileKindOf(List<string> headerLines)
    {
        if (IsCombinedStart(headerLines[0]))
        {
            return FileDiffKind.Combined;
        }

        if (headerLines.Any(IsSubmoduleModeLine))
        {
            return FileDiffKind.Submodule;
        }

        return headerLines.Any(IsBinaryLine) ? FileDiffKind.Binary : FileDiffKind.Text;
    }

    // Git writes a mode in lines such as "index 75412d4..378a4d7 160000" and "new file mode 160000".
    private static bool IsSubmoduleModeLine(string line)
    {
        var namesAMode = line.StartsWith(IndexPrefix, StringComparison.Ordinal) || line.Contains(ModeWord, StringComparison.Ordinal);
        return namesAMode && line.EndsWith(SubmoduleMode, StringComparison.Ordinal);
    }

    private static bool IsBinaryLine(string line) =>
        line.StartsWith(BinaryStart, StringComparison.Ordinal) && line.EndsWith(BinaryEnd, StringComparison.Ordinal);

    private static DiffHunk ReadHunk(LineCursor lines, string path)
    {
        var header = HunkHeaderPattern().Match(lines.Current);
        if (!header.Success)
        {
            throw UnknownLine(lines, path);
        }

        lines.Take();
        var oldCount = CountOf(header.Groups["oldCount"]);
        var newCount = CountOf(header.Groups["newCount"]);
        var oldLeft = oldCount;
        var newLeft = newCount;
        var hunkLines = new List<DiffLine>();
        while (oldLeft > 0 || newLeft > 0 || IsNoNewlineMarker(lines, hunkLines))
        {
            if (IsNoNewlineMarker(lines, hunkLines))
            {
                lines.Take();
                hunkLines[^1] = hunkLines[^1] with { EndsWithoutNewline = true };
                continue;
            }

            var line = lines.IsAtEnd ? string.Empty : lines.Current;
            var kind = LineKindOf(line) ?? throw CountMismatch(lines, path);
            oldLeft -= kind == DiffLineKind.Added ? 0 : 1;
            newLeft -= kind == DiffLineKind.Removed ? 0 : 1;
            if (oldLeft < 0 || newLeft < 0)
            {
                throw CountMismatch(lines, path);
            }

            lines.Take();
            hunkLines.Add(new DiffLine(kind, line[1..]));
        }

        return new DiffHunk(
            int.Parse(header.Groups["oldStart"].Value),
            oldCount,
            int.Parse(header.Groups["newStart"].Value),
            newCount,
            header.Groups["heading"].Value,
            hunkLines);
    }

    // The marker of a missing newline follows the last line of a hunk too.
    private static bool IsNoNewlineMarker(LineCursor lines, List<DiffLine> hunkLines) =>
        !lines.IsAtEnd && hunkLines.Count > 0 && lines.Current.StartsWith(NoNewlinePrefix);

    // Git leaves out a count of 1.
    private static int CountOf(Group count) => count.Success ? int.Parse(count.Value) : 1;

    private static DiffLineKind? LineKindOf(string line) => line.Length == 0 ? null : DiffLinePrefix.KindOf(line[0]);

    // The "---" and "+++" lines name the file without doubt.
    // A binary file or a change of mode only has none and the "diff --git" line is used.
    private static string PathOf(List<string> headerLines)
    {
        var newName = NameAfter(headerLines, NewNamePrefix);
        if (newName is not null && newName != NoFile)
        {
            return GitQuotedPath.Unquote(newName)[PathPrefixLength..];
        }

        var oldName = NameAfter(headerLines, OldNamePrefix);
        if (oldName is not null && oldName != NoFile)
        {
            return GitQuotedPath.Unquote(oldName)[PathPrefixLength..];
        }

        var start = headerLines[0];
        var combinedStart = CombinedStarts.FirstOrDefault(combined => start.StartsWith(combined, StringComparison.Ordinal));
        return combinedStart is null
            ? PathOfFileStart(start[FileStart.Length..])
            : GitQuotedPath.Unquote(start[combinedStart.Length..]);
    }

    // Without a rename both paths of "a/<path> b/<path>" are the same and take equal halves of the text.
    private static string PathOfFileStart(string paths)
    {
        if (paths.StartsWith('"'))
        {
            return GitQuotedPath.Unquote(paths)[PathPrefixLength..];
        }

        var pathLength = (paths.Length - PathPrefixLength - PathSeparator.Length) / 2;
        return paths.Substring(PathPrefixLength, pathLength);
    }

    private static string? NameAfter(List<string> headerLines, string prefix) =>
        headerLines.FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..].TrimEnd(NameEnd);

    private static FormatException UnknownLine(LineCursor lines, string path) =>
        new($"Line {lines.Number} of the diff of {path} is not a diff line: {lines.Current}");

    private static FormatException CountMismatch(LineCursor lines, string path) =>
        new($"Line {lines.Number} of the diff of {path} does not match the line counts of its hunk header.");

    [GeneratedRegex(@"^@@ -(?<oldStart>\d+)(,(?<oldCount>\d+))? \+(?<newStart>\d+)(,(?<newCount>\d+))? @@ ?(?<heading>.*)$")]
    private static partial Regex HunkHeaderPattern();

    private class LineCursor
    {
        private readonly string[] _lines;
        private readonly int _count;
        private int _position;

        public LineCursor(string text)
        {
            _lines = text.Split('\n');

            // Git ends its output with a line feed and Split then returns an empty last line.
            _count = text.Length == 0 || text.EndsWith('\n') ? _lines.Length - 1 : _lines.Length;
        }

        public bool IsAtEnd => _position >= _count;

        public string Current => _lines[_position];

        // Counted from 1 for messages.
        public int Number => _position + 1;

        public string Take() => _lines[_position++];
    }
}
