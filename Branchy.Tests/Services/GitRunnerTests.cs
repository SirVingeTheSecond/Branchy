using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class GitRunnerTests : IDisposable
{
    private readonly GitRunner _runner = new(new Dictionary<string, string>());
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    // The alias runs a shell that prints a line and then waits like a slow network command.
    [Fact]
    public async Task RunAsync_WithALoggedCommandThatIsStopped_LogsWhatGitPrintedWithoutAnExitCode()
    {
        var logged = new List<GitCommandRecord>();
        _runner.CommandLogged += logged.Add;
        var command = new GitCommand(_repository.Path, ["-c", "alias.wait=!echo started && sleep 30", "wait"]) { IsLogged = true };
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var run = () => _runner.RunAsync(command, stop.Token);

        await run.Should().ThrowAsync<OperationCanceledException>();
        logged.Should().ContainSingle().Which.Should().Match<GitCommandRecord>(record =>
            record.ExitCode == null && record.Output.Contains("started"));
    }
}
