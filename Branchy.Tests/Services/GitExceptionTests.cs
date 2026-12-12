using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitExceptionTests
{
    [Fact]
    public void Constructor_WithAnErrorAndAHint_UsesTheErrorWithoutItsPrefix()
    {
        var exception = new GitException("fatal: not a git repository\nhint: run git init\n");

        exception.Message.Should().Be("not a git repository");
    }

    [Fact]
    public void Constructor_WithAConflictOnlyOnStandardOutput_UsesTheConflictLines()
    {
        var exception = new GitException(
            "From C:/remote\n * branch main -> FETCH_HEAD\n",
            "Auto-merging file.txt\nCONFLICT (content): Merge conflict in file.txt\nAutomatic merge failed; fix conflicts and then commit the result.\n");

        exception.Message.Should().Be("CONFLICT (content): Merge conflict in file.txt");
    }

    [Theory]
    [InlineData("fatal: pathspec 'x' did not match any files\nhint: check the path\n", "", "pathspec 'x' did not match any files")]
    [InlineData("fatal: Unable to create 'C:/repo/.git/worktrees/linked/index.lock': File exists.\n", "", "C:/repo/.git/worktrees/linked/index.lock")]
    [InlineData("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n", "a.txt")]
    [InlineData("", "CONFLICT (content): Merge conflict in a.txt\nCONFLICT (content): Merge conflict in b.txt\n", "b.txt")]
    public void Message_WithRecordedOutput_ContainsTheUsefulPart(string standardError, string standardOutput, string expectedPart)
    {
        new GitException(standardError, standardOutput).Message.Should().Contain(expectedPart).And.NotContainAny("fatal:", "hint:");
    }
}
