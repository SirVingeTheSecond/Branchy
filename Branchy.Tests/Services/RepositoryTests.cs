using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class RepositoryTests
{
    private static readonly FileChange UntrackedFile = new("file.txt", FileChangeKind.Untracked, IsStaged: false);

    private readonly FakeGitService _git = new();

    [Fact]
    public async Task PullAsync_WithAFailingCommand_RethrowsAndStillPublishesTheStatus()
    {
        var repository = await OpenAsync();
        var conflictedStatus = _git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Conflicted, IsStaged: false)] };
        _git.Status = conflictedStatus;
        _git.NextFailure = new GitException("CONFLICT (content): Merge conflict in file.txt");

        var pull = () => repository.PullAsync();

        await pull.Should().ThrowAsync<GitException>();
        repository.Snapshot.Status.Should().Be(conflictedStatus);
    }

    [Fact]
    public async Task CommitAsync_WhileAnotherCommandRuns_WaitsForItToFinish()
    {
        var repository = await OpenAsync();
        var holdPull = HoldNextCommand();

        var pull = repository.PullAsync();
        var commit = repository.CommitAsync("Adding a file");
        var commandsWhilePullRuns = _git.Commands.ToList();
        holdPull.SetResult();
        await Task.WhenAll(pull, commit);

        commandsWhilePullRuns.Should().Equal("pull");
        _git.Commands.Should().Equal("pull", "commit Adding a file");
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
        var push = repository.PushAsync();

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

    [Fact]
    public async Task UnstageAsync_WithARename_UnstagesBothPaths()
    {
        var repository = await OpenAsync();

        await repository.UnstageAsync(new FileChange("new.txt", FileChangeKind.Renamed, IsStaged: true, "old.txt"));

        _git.Commands.Should().Equal("unstage new.txt old.txt");
    }

    private Task<Repository> OpenAsync() => Repository.OpenAsync(_git, "repo");

    private TaskCompletionSource HoldNextCommand()
    {
        var hold = new TaskCompletionSource();
        _git.HoldNextCommand = hold;
        return hold;
    }
}
