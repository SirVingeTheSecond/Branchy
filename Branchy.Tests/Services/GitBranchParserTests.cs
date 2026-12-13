using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitBranchParserTests
{
    [Fact]
    public void Parse_WithLocalAndRemoteBranches_MarksCurrentAndRemote()
    {
        var output = Lines(
            "main\0*\0refs/heads/main\0",
            "feature/login\0 \0refs/heads/feature/login\0login",
            "origin/feature/login\0 \0refs/remotes/origin/feature/login\0feature/login");

        var branches = GitBranchParser.Parse(output);

        branches.Should().Equal(
            new Branch("main", "main", IsCurrent: true, IsRemote: false, "refs/heads/main", RemoteName: null),
            new Branch("feature/login", "feature/login", IsCurrent: false, IsRemote: false, "refs/heads/feature/login", RemoteName: null),
            new Branch("origin/feature/login", "feature/login", IsCurrent: false, IsRemote: true, "refs/remotes/origin/feature/login", "origin"));
    }

    [Theory]
    [InlineData("origin\0 \0refs/remotes/origin/HEAD\0HEAD")]
    [InlineData("git-svn\0 \0refs/remotes/git-svn\0")]
    public void Parse_WithARemoteReferenceThatIsNoRemoteBranch_LeavesItOut(string line)
    {
        var output = Lines("main\0*\0refs/heads/main\0", line);

        var branches = GitBranchParser.Parse(output);

        branches.Select(branch => branch.Name).Should().Equal("main");
    }

    [Fact]
    public void Parse_WithAMalformedLine_Throws()
    {
        var parse = () => GitBranchParser.Parse(Lines("main"));

        parse.Should().Throw<FormatException>();
    }

    private static string Lines(params string[] lines) => string.Join('\n', lines) + '\n';
}
