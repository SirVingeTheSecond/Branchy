using Branchy.Services;
using Branchy.Tests.Support;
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

    [Fact]
    public async Task RunAsync_WhenGitExitsBeforeItReadsItsInput_ThrowsTheFailureOfGit()
    {
        const int LongerThanAPipe = 1_000_000;
        using var gitRepository = new TemporaryGitRepository();
        var command = new GitCommand(gitRepository.Path, ["rev-parse", "--verify", "no-such-revision"])
        {
            StandardInput = new string('x', LongerThanAPipe)
        };

        var run = () => new GitRunner(new Dictionary<string, string>()).RunAsync(command, TestContext.Current.CancellationToken);

        (await run.Should().ThrowAsync<GitException>()).Which.Message.Should().Contain("Needed a single revision");
    }
}
