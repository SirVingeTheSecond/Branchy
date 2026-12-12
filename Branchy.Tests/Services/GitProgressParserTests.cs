using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitProgressParserTests
{
    // A real push covers a step of the local side.
    [Fact]
    public void Parse_WithAStepOfTheRemote_ReadsTitleAndPercent()
    {
        GitProgressParser.Parse("remote: Counting objects: 100% (3/3), done.").Should().Be(new GitProgress("Counting objects", 100));
    }

    // Git ends a step that it cannot measure with a count instead of a percentage.
    [Fact]
    public void Parse_WithAStepWithoutAPercentage_ReturnsNull()
    {
        GitProgressParser.Parse("Enumerating objects: 5, done.").Should().BeNull();
    }
}
