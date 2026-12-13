using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class BranchParserTests
{
    [Fact]
    public void Parse_WithLocalAndRemoteBranches_MarksCurrentAndRemote()
    {
        var output = Lines(
            "main\0*\0refs/heads/main\0",
            "feature/login\0 \0refs/heads/feature/login\0login",
            "origin/feature/login\0 \0refs/remotes/origin/feature/login\0feature/login");

        var branches = BranchParser.Parse(output);

        branches.Should().Equal(
            new Branch("main", "main", IsCurrent: true, "refs/heads/main", RemoteName: null),
            new Branch("feature/login", "feature/login", IsCurrent: false, "refs/heads/feature/login", RemoteName: null),
            new Branch("origin/feature/login", "feature/login", IsCurrent: false, "refs/remotes/origin/feature/login", "origin"));
    }

    [Theory]
    [InlineData("origin\0 \0refs/remotes/origin/HEAD\0HEAD")]
    [InlineData("git-svn\0 \0refs/remotes/git-svn\0")]
    public void Parse_WithARemoteReferenceThatIsNoRemoteBranch_LeavesItOut(string line)
    {
        var output = Lines("main\0*\0refs/heads/main\0", line);

        var branches = BranchParser.Parse(output);

        branches.Select(branch => branch.Name).Should().Equal("main");
    }

    private static string Lines(params string[] lines) => string.Join('\n', lines) + '\n';
}
