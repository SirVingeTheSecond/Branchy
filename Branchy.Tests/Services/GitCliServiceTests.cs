using System.Diagnostics;
using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitCliServiceTests : IDisposable
{
    private readonly GitCliService _git = new();
    private readonly TemporaryGitRepository _gitRepository = new();

    public void Dispose() => _gitRepository.Dispose();

    [Theory]
    [InlineData("Writing objects:  50%\rWriting objects: 100%, done.\n", "Writing objects: 100%, done.\n")]
    [InlineData("first\r\nsecond", "first\nsecond")]
    public void LastStateOfEachLine_WithProgressAndLineEnds_KeepsTheLastStateOfEachLine(string output, string expected) =>
        GitRunner.LastStateOfEachLine(output).Should().Be(expected);

    [Fact]
    public async Task StageAsync_WhileAnotherProcessBrieflyHoldsTheIndexLock_StagesAfterTheLockIsGone()
    {
        _gitRepository.CommitFile("file.txt", "before");
        _gitRepository.WriteFile("file.txt", "after");
        var lockFile = _gitRepository.FullPath(".git/index.lock");
        await File.WriteAllTextAsync(lockFile, string.Empty, TestContext.Current.CancellationToken);

        var stage = _git.StageAsync(_gitRepository.Path, "file.txt");
        await Task.Delay(200, TestContext.Current.CancellationToken);
        File.Delete(lockFile);
        await stage;

        _gitRepository.RunGit(["diff", "--cached", "--name-only"]).Trim().Should().Be("file.txt");
    }

    [Fact]
    public async Task UnstageAsync_WithARename_LeavesNothingStaged()
    {
        _gitRepository.CommitFile("old.txt", "content");
        _gitRepository.RunGit(["mv", "old.txt", "new.txt"]);
        var rename = (await _git.GetStatusAsync(_gitRepository.Path, TestContext.Current.CancellationToken)).Changes.Single();

        await GitOperation.Unstage(rename).Run(_git, await _git.GetLocationAsync(_gitRepository.Path), _ => { }, TestContext.Current.CancellationToken);

        var status = await _git.GetStatusAsync(_gitRepository.Path, TestContext.Current.CancellationToken);
        status.Changes.Should().NotContain(change => change.IsStaged);
    }

    [Fact]
    public async Task RestoreAsync_WithStagedAndUnstagedChanges_KeepsTheStagedContent()
    {
        _gitRepository.CommitFile("file.txt", "committed");
        _gitRepository.WriteFile("file.txt", "staged");
        await _git.StageAsync(_gitRepository.Path, "file.txt");
        _gitRepository.WriteFile("file.txt", "unstaged");

        await _git.RestoreAsync(_gitRepository.Path, "file.txt");

        (await File.ReadAllTextAsync(_gitRepository.FullPath("file.txt"), TestContext.Current.CancellationToken)).Should().Be("staged");
    }

    // The receive-pack command of the remote starts a sleep that waits far longer than the test allows.
    // It writes the Windows process id of the sleep to a file before it waits.
    // The push is cancelled once the file exists, while the sleep certainly runs.
    // Git for Windows' shell starts the sleep outside the process tree that Process.Kill finds.
    [Fact]
    public async Task PushAsync_CancelledWhileTheRemoteDoesNotAnswer_StopsGitAndEveryProcessItStarted()
    {
        const int RemoteWaitSeconds = 60;
        var allowedTime = TimeSpan.FromSeconds(RemoteWaitSeconds / 2);
        var pollInterval = TimeSpan.FromMilliseconds(50);
        var sleepIdFile = Path.Combine(_gitRepository.Path, "sleep-id.txt").Replace('\\', '/');
        using var remote = new TemporaryGitRepository(isBare: true);
        _gitRepository.RunGit(["remote", "add", "origin", remote.Path]);
        _gitRepository.RunGit(["config", "remote.origin.receivepack", $"sleep {RemoteWaitSeconds} & cat /proc/$!/winpid > '{sleepIdFile}'; wait; git-receive-pack"]);
        _gitRepository.CommitFile("file.txt", "content");
        using var cancelPush = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var stopwatch = Stopwatch.StartNew();
        var push = _git.PushAsync(_gitRepository.Path, _ => { }, cancelPush.Token);
        while (!File.Exists(sleepIdFile) || new FileInfo(sleepIdFile).Length == 0)
        {
            stopwatch.Elapsed.Should().BeLessThan(allowedTime, "the remote should start its sleep");
            await Task.Delay(pollInterval, TestContext.Current.CancellationToken);
        }

        await cancelPush.CancelAsync();

        var awaitPush = () => push;
        await awaitPush.Should().ThrowAsync<OperationCanceledException>();
        stopwatch.Elapsed.Should().BeLessThan(allowedTime);
        var sleepId = int.Parse(File.ReadAllText(sleepIdFile));

        // Windows can still list a process for a moment after it was killed.
        while (Process.GetProcesses().Any(process => process.Id == sleepId))
        {
            stopwatch.Elapsed.Should().BeLessThan(allowedTime, "the sleep should be stopped");
            await Task.Delay(pollInterval, TestContext.Current.CancellationToken);
        }
    }
}
