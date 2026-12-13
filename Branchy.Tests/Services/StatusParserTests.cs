using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class StatusParserTests
{
    // Every status output starts with the branch head because Branchy passes "--branch".
    private const string BranchHead = "# branch.head main\0";

    [Fact]
    public void Parse_WithBranchHeaders_ReadsTheCounts()
    {
        var status = StatusParser.Parse("# branch.oid abc\0# branch.head main\0# branch.upstream origin/main\0# branch.ab +2 -3\0");

        status.Upstream.Should().Be(new UpstreamCounts(2, 3));
    }

    // A summary lists each change as its path, kind, side and original path.
    [Theory]
    [InlineData("1 .M N... 100644 100644 100644 aaaaaaa bbbbbbb src/File.cs", "src/File.cs Modified unstaged")]
    [InlineData("1 MM N... 100644 100644 100644 aaaaaaa bbbbbbb File.cs", "File.cs Modified staged | File.cs Modified unstaged")]
    [InlineData("2 R. N... 100644 100644 100644 aaaaaaa aaaaaaa R100 new name.txt\0old name.txt\0? other.txt", "new name.txt Renamed staged old name.txt | other.txt Untracked unstaged")]
    public void Parse_WithEntries_ReadsTheChanges(string entries, string expected)
    {
        var status = StatusParser.Parse(BranchHead + entries + '\0');

        string.Join(" | ", status.Changes.Select(Summarize)).Should().Be(expected);
    }

    [Theory]
    [InlineData("? file.txt\0")]
    [InlineData(BranchHead + "! ignored.txt\0")]
    [InlineData(BranchHead + "1 .M N... too few fields\0")]
    [InlineData(BranchHead + "1 X. N... 100644 100644 100644 aaaaaaa bbbbbbb File.cs\0")]
    public void Parse_WithOutputItDoesNotKnow_Throws(string output)
    {
        var parse = () => StatusParser.Parse(output);

        parse.Should().Throw<FormatException>();
    }

    private static string Summarize(FileChange change)
    {
        string?[] parts = [change.Path, change.Kind.ToString(), change.IsStaged ? "staged" : "unstaged", change.OriginalPath];
        return string.Join(' ', parts.OfType<string>());
    }
}
