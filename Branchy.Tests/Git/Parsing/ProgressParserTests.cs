using Branchy.Git.Parsing;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Git.Parsing;

public class ProgressParserTests
{
    // Git ends a step that it cannot measure with a count instead of a percentage.
    [Theory]
    [InlineData("remote: Counting objects: 100% (3/3), done.", "Counting objects", 100)]
    [InlineData("Enumerating objects: 5, done.", null, null)]
    public void Parse_WithProgressLine_ReadsTheStep(string line, string? title, int? percent)
    {
        var step = ProgressParser.Parse(line);

        (step?.Title, step?.Percent).Should().Be((title, percent));
    }
}
