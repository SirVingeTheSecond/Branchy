using System.Text;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Builds a patch of the selected lines of a diff for git apply.
/// The line rules are git-gui's apply_or_revert_range_or_line in git-gui/lib/diff.tcl.
/// A hunk without a selected line is left out, as GitHub Desktop does.
/// The patch has a plain "---" and "+++" header with the path, as lazygit writes it.
/// git apply misreads the headers of an added or deleted file in a partial patch.
/// </summary>
public static class PatchBuilder
{
    private const string OldPrefix = "a/";
    private const string NewPrefix = "b/";

    // The side of each hunk that git applies the patch to.
    private enum AppliedSide
    {
        Old,
        New
    }

    /// <summary>
    /// Builds a patch that "git apply --cached" applies forward to stage the selected lines.
    /// An unselected removed line stays as context.
    /// An unselected added line is left out.
    /// </summary>
    public static string ForStage(string path, FileDiff diff, LineSelection selection) =>
        Build(path, diff, selection, StageLines, AppliedSide.Old);

    /// <summary>
    /// Builds a patch that "git apply --reverse" applies to take the selected lines back out.
    /// An unselected added line stays as context.
    /// An unselected removed line is left out.
    /// </summary>
    public static string ForReverse(string path, FileDiff diff, LineSelection selection) =>
        Build(path, diff, selection, ReverseLines, AppliedSide.New);

    // git-gui keeps the unselected removed lines in a buffer and writes them before the next context or removed line.
    // A selected added line is written at once.
    // It therefore moves in front of the unselected removed lines just before it.
    private static List<DiffLine> StageLines(DiffHunk hunk, int hunkIndex, LineSelection selection)
    {
        var written = new List<DiffLine>();
        var pending = new List<DiffLine>();
        for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
        {
            var line = hunk.Lines[lineIndex];
            var isSelected = selection.Contains(hunkIndex, lineIndex);
            if (line.Kind == DiffLineKind.Added && isSelected)
            {
                written.Add(line);
            }
            else if (line.Kind == DiffLineKind.Removed && !isSelected)
            {
                pending.Add(line with { Kind = DiffLineKind.Context });
            }
            else
            {
                written.AddRange(pending);
                pending.Clear();
                if (line.Kind != DiffLineKind.Added)
                {
                    written.Add(line);
                }
            }
        }

        written.AddRange(pending);
        return written;
    }

    private static List<DiffLine> ReverseLines(DiffHunk hunk, int hunkIndex, LineSelection selection)
    {
        var written = new List<DiffLine>();
        for (var lineIndex = 0; lineIndex < hunk.Lines.Count; lineIndex++)
        {
            var line = hunk.Lines[lineIndex];
            var isSelected = selection.Contains(hunkIndex, lineIndex);
            if (line.Kind == DiffLineKind.Added && !isSelected)
            {
                written.Add(line with { Kind = DiffLineKind.Context });
            }
            else if (line.Kind != DiffLineKind.Removed || isSelected)
            {
                written.Add(line);
            }
        }

        return written;
    }

    private static string Build(
        string path,
        FileDiff diff,
        LineSelection selection,
        Func<DiffHunk, int, LineSelection, List<DiffLine>> linesOf,
        AppliedSide appliedSide)
    {
        var patch = new StringBuilder()
            .Append("--- ").Append(GitQuotedPath.Quote(OldPrefix + path)).Append('\n')
            .Append("+++ ").Append(GitQuotedPath.Quote(NewPrefix + path)).Append('\n');
        var shift = 0;
        for (var hunkIndex = 0; hunkIndex < diff.Hunks.Count; hunkIndex++)
        {
            if (!selection.HasLineIn(hunkIndex))
            {
                continue;
            }

            var original = diff.Hunks[hunkIndex];
            var lines = WithNewlinesWhereLinesFollow(linesOf(original, hunkIndex, selection));
            var hunk = WithCountsAndStarts(original, lines, appliedSide, shift);
            shift += appliedSide == AppliedSide.Old ? hunk.NewCount - hunk.OldCount : hunk.OldCount - hunk.NewCount;
            AppendHunk(patch, hunk);
        }

        return patch.ToString();
    }

    // A line that ends without a newline must be the last line of each side it is on.
    // A removed or added line that is not the last of its side gets its newline back.
    // git-gui's buffer can write a context line without a newline before an added line.
    // Such a line is written as a removed line without a newline and an added line with one.
    private static List<DiffLine> WithNewlinesWhereLinesFollow(List<DiffLine> lines)
    {
        var result = new List<DiffLine>();
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var isLastOld = IsLastOfSide(lines, index, DiffLineKind.Removed);
            var isLastNew = IsLastOfSide(lines, index, DiffLineKind.Added);
            if (line.Kind == DiffLineKind.Context && line.EndsWithoutNewline && isLastOld != isLastNew)
            {
                result.Add(line with { Kind = DiffLineKind.Removed, EndsWithoutNewline = isLastOld });
                result.Add(line with { Kind = DiffLineKind.Added, EndsWithoutNewline = isLastNew });
                continue;
            }

            var isLastOfItsSides = line.Kind switch
            {
                DiffLineKind.Removed => isLastOld,
                DiffLineKind.Added => isLastNew,
                _ => isLastOld && isLastNew
            };
            result.Add(line with { EndsWithoutNewline = line.EndsWithoutNewline && isLastOfItsSides });
        }

        return result;
    }

    // The old side is the context and removed lines, the new side the context and added lines.
    private static bool IsLastOfSide(List<DiffLine> lines, int index, DiffLineKind changeOfSide) =>
        !lines.Skip(index + 1).Any(line => line.Kind == DiffLineKind.Context || line.Kind == changeOfSide);

    // The side git applies the patch to keeps the hunk's start.
    // The other side starts where the applied side starts, moved by the lines the hunks before it added or removed.
    // An empty side starts on the line before its first line, as git writes it.
    private static DiffHunk WithCountsAndStarts(DiffHunk original, List<DiffLine> lines, AppliedSide appliedSide, int shift)
    {
        var oldCount = lines.Count(line => line.Kind != DiffLineKind.Added);
        var newCount = lines.Count(line => line.Kind != DiffLineKind.Removed);
        var (appliedStart, appliedCount, otherCount) = appliedSide == AppliedSide.Old
            ? (original.OldStart, oldCount, newCount)
            : (original.NewStart, newCount, oldCount);
        var firstApplied = appliedCount > 0 ? appliedStart : appliedStart + 1;
        var otherStart = otherCount > 0 ? firstApplied + shift : firstApplied + shift - 1;
        return appliedSide == AppliedSide.Old
            ? original with { OldCount = oldCount, NewStart = otherStart, NewCount = newCount, Lines = lines }
            : original with { OldStart = otherStart, OldCount = oldCount, NewCount = newCount, Lines = lines };
    }

    private static void AppendHunk(StringBuilder patch, DiffHunk hunk)
    {
        patch.Append(hunk.HeaderLine).Append('\n');
        foreach (var line in hunk.Lines)
        {
            patch.Append(DiffLinePrefix.Of(line.Kind)).Append(line.Text).Append('\n');
            if (line.EndsWithoutNewline)
            {
                patch.Append(DiffLine.NoNewlineMarker).Append('\n');
            }
        }
    }
}
