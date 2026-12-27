using Branchy.Processes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Processes;

public class CommandLineTests
{
    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData(@"C:\folder\file", "\"C:\\folder\\file\"")]
    [InlineData(@"C:\folder\", "\"C:\\folder\\\\\"")]
    [InlineData("\\\"", "\"\\\\\\\"\"")]
    public void Of_WithQuotesAndBackslashes_EscapesThemForTheReceiver(string argument, string expected)
    {
        CommandLine.Of("git", [argument]).Should().Be("git " + expected);
    }
}
