using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitProgressParserTests
{
    // Git ends a step that it cannot measure with a count instead of a percentage.
    [Theory]
    [InlineData("remote: Counting objects: 100% (3/3), done.", "Counting objects", 100)]
    [InlineData("Enumerating objects: 5, done.", null, null)]
    public void Parse_WithProgressLine_ReadsTheStep(string line, string? title, int? percent)
    {
        var step = GitProgressParser.Parse(line);

        (step?.Title, step?.Percent).Should().Be((title, percent));
    }
}
