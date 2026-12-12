using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class RepositoryTests
{
    private static readonly FileChange UntrackedFile = new("file.txt", FileChangeKind.Untracked, IsStaged: false);

    private static readonly Dictionary<string, GitOperation> Operations = new()
    {
        ["pull"] = GitOperation.Pull,
        ["push"] = GitOperation.Push,
        ["commit"] = GitOperation.Commit("Adding a file"),
        ["stage"] = GitOperation.Stage(UntrackedFile)
    };

    private readonly FakeGitService _git = new();

    [Fact]
    public async Task RunAsync_WithAFailingCommand_RethrowsAndStillPublishesTheStatus()
    {
        var repository = await OpenAsync();
        var conflictedStatus = _git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Conflicted, IsStaged: false)] };
        _git.Status = conflictedStatus;
        _git.NextFailure = new GitException("CONFLICT (content): Merge conflict in file.txt");

        var pull = () => repository.RunAsync(GitOperation.Pull);

        await pull.Should().ThrowAsync<GitException>();
        repository.Snapshot.Status.Should().Be(conflictedStatus);
    }

    // A push leaves the index alone and therefore lets a stage run beside it.
    public static TheoryData<string, string, bool> RunningAndNextOperations => new()
    {
        { "pull", "commit", true },
        { "push", "pull", true },
        { "push", "stage", false }
    };

    [Theory]
    [MemberData(nameof(RunningAndNextOperations))]
    public async Task RunAsync_WhileAnotherOperationRuns_WaitsOnlyWhenTheyShareALock(string running, string next, bool waits)
    {
        var repository = await OpenAsync();
        var holdFirst = HoldNextCommand();

        var first = repository.RunAsync(Operations[running]);
        var second = repository.RunAsync(Operations[next]);
        var startedBeside = _git.Commands.Count == 2;
        holdFirst.SetResult();
        await Task.WhenAll(first, second);

        startedBeside.Should().Be(!waits);
    }

    [Fact]
    public async Task IsBusy_AfterAStageFinishesWhileAPushRuns_StaysTrue()
    {
        var repository = await OpenAsync();
        var holdPush = HoldNextCommand();
        var push = repository.RunAsync(GitOperation.Push);

        await repository.RunAsync(GitOperation.Stage(UntrackedFile));
        var isBusyWhilePushRuns = repository.IsBusy;
        holdPush.SetResult();
        await push;

        isBusyWhilePushRuns.Should().BeTrue();
    }

    [Fact]
    public async Task RunAsync_WithAPushThatReportsAStep_KeepsTheStepThroughAStageUntilThePushEnds()
    {
        var repository = await OpenAsync();
        var step = new GitProgress("Writing objects", 50);
        _git.NextProgress = step;
        var holdPush = HoldNextCommand();

        var push = repository.RunAsync(GitOperation.Push);
        await repository.RunAsync(GitOperation.Stage(UntrackedFile));
        var progressWhilePushRuns = repository.Progress;
        holdPush.SetResult();
        await push;

        progressWhilePushRuns.Should().Be(new OperationProgress(GitOperation.Push.Name, step));
        repository.Progress.Should().BeNull();
    }

    [Fact]
    public async Task OpenAsync_WithAGitOlderThanTheMinimum_RefusesToOpen()
    {
        _git.Version = new Version(2, 40, 1);

        var open = OpenAsync;

        await open.Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task GetDiffAsync_WhileAWriteRuns_ReturnsWithoutWaiting()
    {
        var repository = await OpenAsync();
        var holdPush = HoldNextCommand();
        _git.Diff = "diff";
        var push = repository.RunAsync(GitOperation.Push);

        var diff = await repository.GetDiffAsync(new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false), CancellationToken.None);
        holdPush.SetResult();
        await push;

        diff.Should().Be("diff");
    }

    [Fact]
    public async Task RefreshAsync_WithASlowerEarlierStatus_KeepsTheLaterStatus()
    {
        var repository = await OpenAsync();
        var earlierStatus = _git.Status;
        var slowStatus = new TaskCompletionSource<RepositoryStatus>();
        _git.HoldNextStatus = slowStatus;
        var earlierRefresh = repository.RefreshAsync();
        var laterStatus = earlierStatus with { Changes = [new FileChange("new.txt", FileChangeKind.Untracked, IsStaged: false)] };
        _git.Status = laterStatus;

        await repository.RefreshAsync();
        slowStatus.SetResult(earlierStatus);
        await earlierRefresh;

        repository.Snapshot.Status.Should().Be(laterStatus);
    }

    [Fact]
    public async Task OpenAsync_RefreshesTheIndex()
    {
        await OpenAsync();

        _git.IndexRefreshes.Should().Be(1);
    }

    [Fact]
    public async Task OpenAsync_WithTheIndexLockedByAnotherGit_OpensTheRepository()
    {
        _git.NextIndexRefreshFailure = new GitException("fatal: Unable to create 'C:/repo/.git/index.lock': File exists.");

        var repository = await OpenAsync();

        repository.Path.Should().Be("repo");
    }

    [Fact]
    public async Task GetDiffAsync_WithAStagedChange_ReadsTheStagedDiff()
    {
        _git.StagedDiff = "staged";
        var repository = await OpenAsync();

        var diff = await repository.GetDiffAsync(UntrackedFile with { IsStaged = true }, TestContext.Current.CancellationToken);

        diff.Should().Be("staged");
    }

    private Task<Repository> OpenAsync() => Repository.OpenAsync(_git, "repo");

    private TaskCompletionSource HoldNextCommand()
    {
        var hold = new TaskCompletionSource();
        _git.HoldNextCommand = hold;
        return hold;
    }
}
