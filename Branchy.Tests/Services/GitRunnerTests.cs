using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitRunnerTests
{
    [Theory]
    [InlineData("Writing objects:  50%\rWriting objects: 100%, done.\n", "Writing objects: 100%, done.\n")]
    [InlineData("first\r\nsecond", "first\nsecond")]
    public void LastStateOfEachLine_WithProgressAndLineEnds_KeepsTheLastStateOfEachLine(string output, string expected) =>
        GitRunner.LastStateOfEachLine(output).Should().Be(expected);
}
