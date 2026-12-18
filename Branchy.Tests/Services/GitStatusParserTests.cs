using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitStatusParserTests
{
    // Every status output starts with the branch head because Branchy passes "--branch".
    private const string BranchHead = "# branch.head main\0";

    [Fact]
    public void Parse_WithBranchHeaders_ReadsTheCounts()
    {
        var status = GitStatusParser.Parse("# branch.oid abc\0# branch.head main\0# branch.upstream origin/main\0# branch.ab +2 -3\0");

        status.Upstream.Should().Be(new UpstreamCounts(2, 3));
    }

    // A summary lists each change as its path, kind, side, original path and conflict kind.
    // The unmerged entries are ones that git 2.56.1 printed for a real conflict of each kind, with the object ids shortened.
    [Theory]
    [InlineData("1 .M N... 100644 100644 100644 aaaaaaa bbbbbbb src/File.cs", "src/File.cs Modified unstaged")]
    [InlineData("1 MM N... 100644 100644 100644 aaaaaaa bbbbbbb File.cs", "File.cs Modified staged | File.cs Modified unstaged")]
    [InlineData("2 R. N... 100644 100644 100644 aaaaaaa aaaaaaa R100 new name.txt\0old name.txt\0? other.txt", "new name.txt Renamed staged old name.txt | other.txt Untracked unstaged")]
    [InlineData("u UU N... 100644 100644 100644 100644 df967b9 ba2906d c774709 a.txt", "a.txt Conflicted unstaged BothModified")]
    [InlineData("u AA N... 000000 100644 100644 100644 0000000 ba2906d c774709 a.txt", "a.txt Conflicted unstaged BothAdded")]
    [InlineData("u DD N... 100644 000000 000000 000000 df967b9 0000000 0000000 a.txt", "a.txt Conflicted unstaged BothDeleted")]
    [InlineData("u AU N... 000000 100644 000000 100644 0000000 df967b9 0000000 a.txt", "a.txt Conflicted unstaged AddedByUs")]
    [InlineData("u UA N... 000000 000000 100644 100644 0000000 0000000 df967b9 a.txt", "a.txt Conflicted unstaged AddedByThem")]
    [InlineData("u DU N... 100644 000000 100644 100644 df967b9 0000000 c774709 a.txt", "a.txt Conflicted unstaged DeletedByUs")]
    [InlineData("u UD N... 100644 100644 000000 100644 df967b9 ba2906d 0000000 a.txt", "a.txt Conflicted unstaged DeletedByThem")]
    public void Parse_WithEntries_ReadsTheChanges(string entries, string expected)
    {
        var status = GitStatusParser.Parse(BranchHead + entries + '\0');

        string.Join(" | ", status.Changes.Select(Summarize)).Should().Be(expected);
    }

    // The unmerged code "MM" is made up and git never prints it.
    [Theory]
    [InlineData("? file.txt\0")]
    [InlineData(BranchHead + "! ignored.txt\0")]
    [InlineData(BranchHead + "1 .M N... too few fields\0")]
    [InlineData(BranchHead + "1 X. N... 100644 100644 100644 aaaaaaa bbbbbbb File.cs\0")]
    [InlineData(BranchHead + "u MM N... 100644 100644 100644 100644 df967b9 ba2906d c774709 a.txt\0")]
    public void Parse_WithOutputItDoesNotKnow_Throws(string output)
    {
        var parse = () => GitStatusParser.Parse(output);

        parse.Should().Throw<FormatException>();
    }

    private static string Summarize(FileChange change)
    {
        string?[] parts = [change.Path, change.Kind.ToString(), change.IsStaged ? "staged" : "unstaged", change.OriginalPath, change.Conflict?.ToString()];
        return string.Join(' ', parts.OfType<string>());
    }
}
