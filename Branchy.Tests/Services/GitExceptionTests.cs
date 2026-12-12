using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitExceptionTests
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
}
