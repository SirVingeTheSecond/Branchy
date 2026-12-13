using System.Diagnostics;
using Branchy.Models;
using Avalonia.Threading;
using Branchy.Services;
using Branchy.Tests.Views;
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

    // The alias runs a shell that writes its Windows process id to a file and then prints without end.
    // The shell waits for yes and ends only when both are stopped.
    [Fact]
    public async Task RunAsync_WithOutputOverTheLimit_StopsAndMarksTheResult()
    {
        var shellIdFile = Path.Combine(_repository.Path, "shell-id.txt").Replace('\\', '/');
        var command = new GitCommand(_repository.Path, ["-c", $"alias.flood=!cat /proc/$$/winpid > '{shellIdFile}' && yes", "flood"])
        {
            OutputLimit = 1000,
            Timeout = TimeSpan.FromSeconds(30)
        };

        var result = await _runner.RunAsync(command, TestContext.Current.CancellationToken);

        result.Should().Match<GitResult>(read => read.IsOverLimit && read.Output.Length == 0);
        var shellId = int.Parse(await File.ReadAllTextAsync(shellIdFile, TestContext.Current.CancellationToken));
        Process.GetProcesses().Should().NotContain(process => process.Id == shellId);
    }

    // "rev-parse --sq-quote" prints its argument quoted on one line ending in a line feed.
    [Fact]
    public async Task RunAsync_WithOutputLineHandler_EndsLinesAtLineFeedOnly()
    {
        var lines = new List<string>();
        var command = new GitCommand(_repository.Path, ["rev-parse", "--sq-quote", "first\rsecond"]) { OnOutputLine = lines.Add };

        var result = await _runner.RunAsync(command, TestContext.Current.CancellationToken);

        lines.Should().Equal(" 'first\rsecond'");
        result.Output.Should().BeEmpty();
    }

    // The headless session runs the call on its UI thread with the dispatcher as the context, as the app does.
    [Fact]
    public Task RunAsync_FromTheUIThread_PassesOutputLinesOffIt() =>
        HeadlessTestApp.Session.Dispatch(
            async () =>
            {
                var linesOnTheUIThread = 0;
                var command = new GitCommand(_repository.Path, ["rev-parse", "--sq-quote", "first"])
                {
                    OnOutputLine = _ => linesOnTheUIThread += Dispatcher.UIThread.CheckAccess() ? 1 : 0
                };

                await _runner.RunAsync(command, TestContext.Current.CancellationToken);

                linesOnTheUIThread.Should().Be(0);
                return true;
            },
            CancellationToken.None);
}
