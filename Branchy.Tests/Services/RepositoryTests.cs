using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class RepositoryTests
{
    private readonly FakeGitService _git = new();

    [Fact]
    public Task PullAsync_WithAFailingCommand_RethrowsAndStillPublishesTheStatus() => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var conflictedStatus = _git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false)] };
        _git.Status = conflictedStatus;
        _git.NextFailure = new GitException("CONFLICT (content): Merge conflict in file.txt");

        var pull = () => repository.PullAsync();

        await pull.Should().ThrowAsync<GitException>();
        repository.Snapshot.Status.Should().Be(conflictedStatus);
    });

    [Fact]
    public Task CommitAsync_WhileAnotherCommandRuns_WaitsForItToFinish() => UIThread.Run(async () =>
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
    });

    [Fact]
    public Task RefreshAsync_WithASlowerEarlierStatus_KeepsTheLaterStatus() => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var earlierStatus = _git.Status;
        var slowStatus = new TaskCompletionSource<RepositoryStatus>();
        _git.NextStatusHold = slowStatus;
        var earlierRefresh = repository.RefreshAsync();
        var laterStatus = earlierStatus with { Changes = [new FileChange("new.txt", FileChangeKind.Untracked, IsStaged: false)] };
        _git.Status = laterStatus;

        await repository.RefreshAsync();
        slowStatus.SetResult(earlierStatus);
        await earlierRefresh;

        repository.Snapshot.Status.Should().Be(laterStatus);
    });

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
        _git.NextCommandHold = hold;
        return hold;
    }
}
