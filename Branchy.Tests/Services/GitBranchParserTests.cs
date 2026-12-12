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
            new Branch("main", "main", IsCurrent: true, IsRemote: false),
            new Branch("feature/login", "feature/login", IsCurrent: false, IsRemote: false),
            new Branch("origin/feature/login", "feature/login", IsCurrent: false, IsRemote: true));
    }

    [Fact]
    public void Parse_WithTheRemoteHeadReference_LeavesItOut()
    {
        var output = Lines("main\0*\0refs/heads/main\0", "origin\0 \0refs/remotes/origin/HEAD\0HEAD");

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
