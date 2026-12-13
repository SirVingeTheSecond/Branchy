using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitStatusParserTests
{
    [Fact]
    public void Parse_WithBranchHeaders_ReadsTheCounts()
    {
        var status = GitStatusParser.Parse("# branch.oid abc\0# branch.head main\0# branch.upstream origin/main\0# branch.ab +2 -3\0");

        status.Upstream.Should().Be(new UpstreamCounts(2, 3));
    }

    [Fact]
    public void Parse_WithoutTheBranchHeadHeader_Throws()
    {
        var parse = () => GitStatusParser.Parse("? file.txt\0");

        parse.Should().Throw<FormatException>();
    }

    [Fact]
    public void Parse_WithOneChangedFile_ReturnsItsKindAndSide()
    {
        var status = GitStatusParser.Parse(Entries("1 .M N... 100644 100644 100644 aaaaaaa bbbbbbb src/File.cs"));

        status.Changes.Should().Equal(new FileChange("src/File.cs", FileChangeKind.Modified, IsStaged: false));
    }

    // The first seven entries are ones that git 2.56.1 printed for a real conflict of each kind, with the object ids shortened.
    // The last one is made up with a code git never prints.
    [Theory]
    [InlineData("u UU N... 100644 100644 100644 100644 df967b9 ba2906d c774709 a.txt", ConflictKind.BothModified)]
    [InlineData("u AA N... 000000 100644 100644 100644 0000000 ba2906d c774709 a.txt", ConflictKind.BothAdded)]
    [InlineData("u DD N... 100644 000000 000000 000000 df967b9 0000000 0000000 a.txt", ConflictKind.BothDeleted)]
    [InlineData("u AU N... 000000 100644 000000 100644 0000000 df967b9 0000000 a.txt", ConflictKind.AddedByUs)]
    [InlineData("u UA N... 000000 000000 100644 100644 0000000 0000000 df967b9 a.txt", ConflictKind.AddedByThem)]
    [InlineData("u DU N... 100644 000000 100644 100644 df967b9 0000000 c774709 a.txt", ConflictKind.DeletedByUs)]
    [InlineData("u UD N... 100644 100644 000000 100644 df967b9 ba2906d 0000000 a.txt", ConflictKind.DeletedByThem)]
    [InlineData("u MM N... 100644 100644 100644 100644 df967b9 ba2906d c774709 a.txt", null)]
    public void Parse_WithUnmergedEntry_ReadsItsConflictKind(string entry, ConflictKind? expected)
    {
        var parse = () => GitStatusParser.Parse(Entries(entry)).Changes.Single();

        if (expected is { } conflict)
        {
            parse().Should().Be(new FileChange("a.txt", FileChangeKind.Conflicted, IsStaged: false, Conflict: conflict));
        }
        else
        {
            parse.Should().Throw<FormatException>().WithMessage("*u MM N...*");
        }
    }

    [Fact]
    public void Parse_WithAFileChangedInIndexAndWorkingTree_ReturnsOneChangeForEach()
    {
        var status = GitStatusParser.Parse(Entries("1 MM N... 100644 100644 100644 aaaaaaa bbbbbbb File.cs"));

        status.Changes.Should().Equal(
            new FileChange("File.cs", FileChangeKind.Modified, IsStaged: true),
            new FileChange("File.cs", FileChangeKind.Modified, IsStaged: false));
    }

    [Fact]
    public void Parse_WithARename_ReadsTheOriginalPathFromTheNextEntry()
    {
        var status = GitStatusParser.Parse(Entries(
            "2 R. N... 100644 100644 100644 aaaaaaa aaaaaaa R100 new name.txt",
            "old name.txt",
            "? other.txt"));

        status.Changes.Should().Equal(
            new FileChange("new name.txt", FileChangeKind.Renamed, IsStaged: true, "old name.txt"),
            new FileChange("other.txt", FileChangeKind.Untracked, IsStaged: false));
    }

    [Theory]
    [InlineData("! ignored.txt")]
    [InlineData("1 .M N... too few fields")]
    [InlineData("1 X. N... 100644 100644 100644 aaaaaaa bbbbbbb File.cs")]
    public void Parse_WithAnEntryItDoesNotKnow_Throws(string entry)
    {
        var parse = () => GitStatusParser.Parse(Entries(entry));

        parse.Should().Throw<FormatException>();
    }

    // Every status output starts with the branch head because Branchy passes "--branch".
    private static string Entries(params string[] entries) => string.Join('\0', ["# branch.head main", .. entries]) + '\0';
}
