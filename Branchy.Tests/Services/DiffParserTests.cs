using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class DiffParserTests
{
    // Each sample is what "git diff-files -p -U3" of git 2.56.1 printed for one file.
    private static readonly Dictionary<string, string> RecordedDiffs = new()
    {
        ["two hunks"] = "diff --git a/two.txt b/two.txt\nindex 08fe19c..e5578ad 100644\n--- a/two.txt\n+++ b/two.txt\n@@ -1,5 +1,5 @@\n 1\n-2\n+X\n 3\n 4\n 5\n@@ -8,5 +8,5 @@\n 8\n 9\n 10\n-11\n+Y\n 12\n",
        ["no newline on each side"] = "diff --git a/nonl.txt b/nonl.txt\nindex 0a207c0..817f660 100644\n--- a/nonl.txt\n+++ b/nonl.txt\n@@ -1,2 +1,2 @@\n a\n-b\n\\ No newline at end of file\n+c\n\\ No newline at end of file\n",
        ["CRLF lines"] = "diff --git a/crlf.txt b/crlf.txt\nindex c30dea8..57213eb 100644\n--- a/crlf.txt\n+++ b/crlf.txt\n@@ -1,2 +1,2 @@\n a\r\n-b\r\n+B\r\n",
        ["binary file with a space in its name"] = "diff --git a/b in.dat b/b in.dat\nindex f76dd23..6b2aaa7 100644\nBinary files a/b in.dat and b/b in.dat differ\n",
        ["unmerged path"] = "diff --cc two.txt\nindex 8552b38,e5578ad..0000000\n--- a/two.txt\n+++ b/two.txt\n@@@ -1,5 -1,5 +1,9 @@@\n  1\n++<<<<<<< HEAD\n +M\n++=======\n+ X\n++>>>>>>> other\n  3\n  4\n  5\n",
        ["unmerged path deleted on one side"] = "* Unmerged path d.txt\n",
        ["submodule"] = "diff --git a/sub b/sub\nindex 75412d4..378a4d7 160000\n--- a/sub\n+++ b/sub\n@@ -1 +1 @@\n-Subproject commit 75412d47396f3b3502934db4888b629a3280b1ab\n+Subproject commit 378a4d7ddb8a010756deffa7e7a6ebeaa813b2dd\n",
        ["hunk header without counts and a quoted path"] = "diff --git \"a/d\\303\\244.txt\" \"b/d\\303\\244.txt\"\nindex 587be6b..975fbec 100644\n--- \"a/d\\303\\244.txt\"\n+++ \"b/d\\303\\244.txt\"\n@@ -1 +1 @@\n-x\n+y\n",
        ["one line too few"] = "diff --git a/two.txt b/two.txt\nindex 08fe19c..e5578ad 100644\n--- a/two.txt\n+++ b/two.txt\n@@ -1,5 +1,5 @@\n 1\n-2\n+X\n 3\n 4\n@@ -8,5 +8,5 @@\n 8\n 9\n 10\n-11\n+Y\n 12\n"
    };

    // A summary lists each hunk as its counts and each line as its kind and text.
    // "=" marks context and "$" a line that ends without a newline.
    [Theory]
    [InlineData("two hunks", "two.txt Text @-1,5+1,5 =1 -2 +X =3 =4 =5 @-8,5+8,5 =8 =9 =10 -11 +Y =12")]
    [InlineData("no newline on each side", "nonl.txt Text @-1,2+1,2 =a -b$ +c$")]
    [InlineData("CRLF lines", "crlf.txt Text @-1,2+1,2 =a\r -b\r +B\r")]
    [InlineData("binary file with a space in its name", "b in.dat Binary")]
    [InlineData("unmerged path", "two.txt Combined")]
    [InlineData("unmerged path deleted on one side", "d.txt Combined")]
    [InlineData("submodule", "sub Submodule @-1,1+1,1 -Subproject commit 75412d47396f3b3502934db4888b629a3280b1ab +Subproject commit 378a4d7ddb8a010756deffa7e7a6ebeaa813b2dd")]
    [InlineData("hunk header without counts and a quoted path", "d\u00e4.txt Text @-1,1+1,1 -x +y")]
    [InlineData("one line too few", "FormatException: Line 11 of the diff of two.txt does not match the line counts of its hunk header.")]
    public void Parse_WithRecordedDiff_ReadsFilesHunksAndLines(string sample, string expected)
    {
        string summary;
        try
        {
            summary = Summarize(DiffParser.Parse(RecordedDiffs[sample]).Single());
        }
        catch (FormatException exception)
        {
            summary = $"{nameof(FormatException)}: {exception.Message}";
        }

        summary.Should().Be(expected);
    }

    private static string Summarize(FileDiff file) =>
        string.Join(' ', file.Hunks.SelectMany(SummarizeHunk).Prepend(file.Kind.ToString()).Prepend(file.Path));

    private static IEnumerable<string> SummarizeHunk(DiffHunk hunk) =>
        hunk.Lines.Select(SummarizeLine).Prepend($"@-{hunk.OldStart},{hunk.OldCount}+{hunk.NewStart},{hunk.NewCount}");

    private static string SummarizeLine(DiffLine line)
    {
        var kind = line.Kind switch
        {
            DiffLineKind.Context => "=",
            DiffLineKind.Added => "+",
            DiffLineKind.Removed => "-",
            _ => throw new ArgumentOutOfRangeException(nameof(line), line.Kind, "Unknown line kind.")
        };
        return kind + line.Text + (line.EndsWithoutNewline ? "$" : string.Empty);
    }
}
