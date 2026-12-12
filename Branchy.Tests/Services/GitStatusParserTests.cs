using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitStatusParserTests
{
    [Fact]
    public void Parse_WithBranchHeaders_ReadsNameAndCounts()
    {
        var status = GitStatusParser.Parse("# branch.oid abc\0# branch.head main\0# branch.upstream origin/main\0# branch.ab +2 -3\0");

        status.Branch.Should().Be(new BranchStatus("main", 2, 3));
    }

    [Fact]
    public void Parse_WithoutTheBranchHeadHeader_Throws()
    {
        var parse = () => GitStatusParser.Parse("? file.txt\0");

        parse.Should().Throw<FormatException>();
    }

    [Theory]
    [InlineData("1 .M N... 100644 100644 100644 aaaaaaa bbbbbbb src/File.cs", FileChangeKind.Modified, false)]
    [InlineData("u UU N... 100644 100644 100644 100644 aaaaaaa bbbbbbb ccccccc src/File.cs", FileChangeKind.Conflicted, false)]
    public void Parse_WithOneChangedFile_ReturnsItsKindAndSide(string entry, FileChangeKind kind, bool isStaged)
    {
        var status = GitStatusParser.Parse(Entries(entry));

        status.Changes.Should().Equal(new FileChange("src/File.cs", kind, isStaged));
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
