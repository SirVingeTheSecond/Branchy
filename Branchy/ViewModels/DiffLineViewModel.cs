using Branchy.Models;

namespace Branchy.ViewModels;

// Rows compare by reference because the list finds a row by equality and two rows can have the same text.
public class DiffLineViewModel(string text, int? hunkIndex = null, DiffLine? line = null, int? lineIndex = null)
{
    public string Text { get; } = text;

    public int? HunkIndex { get; } = hunkIndex;

    public DiffLine? Line { get; } = line;

    public int? LineIndex { get; } = lineIndex;

    public bool IsAdded => Line?.Kind == DiffLineKind.Added;

    public bool IsRemoved => Line?.Kind == DiffLineKind.Removed;

    public bool IsDimmed => Line is null;

    public static IReadOnlyList<DiffLineViewModel> LinesOf(FileDiff diff)
    {
        var rows = diff.HeaderLines.Select(line => new DiffLineViewModel(line)).ToList();
        for (var hunkIndex = 0; hunkIndex < diff.Hunks.Count; hunkIndex++)
        {
            var hunk = diff.Hunks[hunkIndex];
            rows.Add(new DiffLineViewModel(hunk.HeaderLine, hunkIndex));
            for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
            {
                var line = hunk.Lines[lineIndex];
                rows.Add(new DiffLineViewModel(DiffLinePrefix.Of(line.Kind) + WithoutCarriageReturn(line.Text), hunkIndex, line, lineIndex));
                if (line.EndsWithoutNewline)
                {
                    rows.Add(new DiffLineViewModel(DiffLine.NoNewlineMarker));
                }
            }
        }

        return rows;
    }

    // A carriage return before the line feed would show as a box at the end of the line.
    private static string WithoutCarriageReturn(string text) => text.EndsWith('\r') ? text[..^1] : text;
}
