using Branchy.Git.Parsing;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Git.Parsing;

public class LogParserTests
{
    // Git 2.56.1 printed the line for the last commit of a clone fetched with "--depth 2".
    [Fact]
    public void Parse_AtTheBoundaryOfAShallowClone_GivesTheCommitNoLabel()
    {
        const string line = "ae18e0086336b1edbdd1763206f801cd80a110eb\0ae18e00\0\01700000000\0Branchy Test\0grafted\0second";

        LogParser.Parse(line).Labels.Should().BeEmpty();
    }
}
