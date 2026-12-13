namespace Branchy.Models;

/// <summary>
/// The selected added and removed lines of one <see cref="FileDiff"/>, each as the index of its hunk and its index in that hunk.
/// Context lines never enter the selection.
/// </summary>
public sealed class LineSelection
{
    private readonly HashSet<(int HunkIndex, int LineIndex)> _lines;

    private LineSelection(HashSet<(int HunkIndex, int LineIndex)> lines)
    {
        _lines = lines;
    }

    public bool IsEmpty => _lines.Count == 0;

    /// <summary>
    /// Selects the changed lines among the selected rows of the diff.
    /// A selected hunk header, given with a null line index, selects every changed line of its hunk.
    /// </summary>
    public static LineSelection Of(FileDiff diff, IEnumerable<(int HunkIndex, int? LineIndex)> selectedRows)
    {
        var lines = new HashSet<(int HunkIndex, int LineIndex)>();
        foreach (var (hunkIndex, lineIndex) in selectedRows)
        {
            var hunkLines = diff.Hunks[hunkIndex].Lines;
            IEnumerable<int> indexes = lineIndex is { } index ? [index] : Enumerable.Range(0, hunkLines.Count);
            lines.UnionWith(indexes.Where(index => hunkLines[index].Kind != DiffLineKind.Context).Select(index => (hunkIndex, index)));
        }

        return new LineSelection(lines);
    }

    public bool Contains(int hunkIndex, int lineIndex) => _lines.Contains((hunkIndex, lineIndex));

    public bool HasLineIn(int hunkIndex) => _lines.Any(line => line.HunkIndex == hunkIndex);

    public bool CoversEveryChangedLineOf(FileDiff diff) =>
        _lines.Count == diff.Hunks.Sum(hunk => hunk.Lines.Count(line => line.Kind != DiffLineKind.Context));
}
