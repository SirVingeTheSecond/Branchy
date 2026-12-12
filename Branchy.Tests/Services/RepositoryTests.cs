using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class RepositoryTests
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
    public Task RunAsync_WithAFailingCommand_RethrowsAndStillPublishesTheStatus() => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var conflictedStatus = _git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false)] };
        _git.Status = conflictedStatus;
        _git.NextFailure = new GitException("CONFLICT (content): Merge conflict in file.txt");

        var pull = () => repository.RunAsync(GitOperation.Pull);

        await pull.Should().ThrowAsync<GitException>();
        repository.Snapshot.Status.Should().Be(conflictedStatus);
    });

    // A push leaves the index alone and therefore lets a stage run beside it.
    public static TheoryData<string, string, bool> RunningAndNextOperations => new()
    {
        { "pull", "commit", true },
        { "push", "pull", true },
        { "push", "stage", false }
    };

    [Theory]
    [MemberData(nameof(RunningAndNextOperations))]
    public Task RunAsync_WhileAnotherOperationRuns_WaitsOnlyWhenTheyShareALock(string running, string next, bool waits) => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var holdFirst = HoldNextCommand();

        var first = repository.RunAsync(Operations[running]);
        var second = repository.RunAsync(Operations[next]);
        var startedBeside = _git.Commands.Count == 2;
        holdFirst.SetResult();
        await Task.WhenAll(first, second);

        startedBeside.Should().Be(!waits);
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

    private Task<Repository> OpenAsync() => Repository.OpenAsync(_git, "repo");

    private TaskCompletionSource HoldNextCommand()
    {
        var hold = new TaskCompletionSource();
        _git.NextCommandHold = hold;
        return hold;
    }
}
