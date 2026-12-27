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
        ["fetch"] = GitOperation.Fetch,
        ["commit"] = GitOperation.Commit("Adding a file"),
        ["stage"] = GitOperation.Stage(UntrackedFile)
    };

    private readonly FakeGitService _git = new();

    // A pull that stops on a conflict leaves a merge in progress.
    // A stash pop that stops on a conflict leaves no operation in progress.
    [Theory]
    [InlineData(OperationInProgress.Merge, false)]
    [InlineData(OperationInProgress.None, true)]
    public Task RunAsync_WithAConflict_PublishesTheStatusAndThrowsOnlyWithoutAnOperationInProgress(OperationInProgress operation, bool throws) => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var conflictedStatus = _git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false, Conflict: ConflictKind.BothModified)] };
        var stoppedHead = _git.Head with { OperationInProgress = operation };
        _git.Status = conflictedStatus;
        _git.Head = stoppedHead;
        _git.NextFailure = new GitException("CONFLICT (content): Merge conflict in file.txt");

        var failure = await Record.ExceptionAsync(() => repository.RunAsync(GitOperation.Pull, TestContext.Current.CancellationToken));

        (failure is GitException).Should().Be(throws);
        repository.Snapshot.Status.Should().Be(conflictedStatus);
        repository.Snapshot.Head.Should().Be(stoppedHead);
    });

    // A push and a fetch leave the index alone and therefore let a stage run beside them.
    public static TheoryData<string, string, bool> RunningAndNextOperations => new()
    {
        { "pull", "commit", true },
        { "push", "pull", true },
        { "push", "stage", false },
        { "fetch", "stage", false }
    };

    [Theory]
    [MemberData(nameof(RunningAndNextOperations))]
    public Task RunAsync_WhileAnotherOperationRuns_WaitsOnlyWhenTheyShareALock(string running, string next, bool waits) => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var holdFirst = HoldNextCommand();

        var first = repository.RunAsync(Operations[running], TestContext.Current.CancellationToken);
        var second = repository.RunAsync(Operations[next], TestContext.Current.CancellationToken);
        var startedBeside = _git.Commands.Count == 2;
        holdFirst.SetResult();
        await Task.WhenAll(first, second);

        startedBeside.Should().Be(!waits);
    });

    [Fact]
    public Task RunAsync_CancelledWhileWaitingForTheIndexLock_ReleasesTheRemoteLock() => UIThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var holdStage = HoldNextCommand();
        var stage = repository.RunAsync(GitOperation.StageAll, TestContext.Current.CancellationToken);
        using var cancelPull = new CancellationTokenSource();
        var pull = repository.RunAsync(GitOperation.Pull, cancelPull.Token);

        await cancelPull.CancelAsync();
        var pullCancellation = await Record.ExceptionAsync(() => pull);
        var push = repository.RunAsync(GitOperation.Push, TestContext.Current.CancellationToken);
        var commandsWhileStageRuns = _git.Commands.ToList();
        holdStage.SetResult();
        await Task.WhenAll(stage, push);

        pullCancellation.Should().BeAssignableTo<OperationCanceledException>();
        commandsWhileStageRuns.Should().Equal("stage all", "push");
    });

    // The changed file time makes git write the index and it fails without a message.
    [Fact]
    public Task OpenAsync_WhileAnotherGitHasTheIndexLocked_ReadsTheRepository() => UIThread.Run(async () =>
    {
        using var temporary = new TemporaryGitRepository();
        temporary.CommitFile("file.txt", "content");
        File.SetLastWriteTimeUtc(temporary.FullPath("file.txt"), DateTime.UtcNow.AddMinutes(-5));
        temporary.WriteFile(".git/index.lock", string.Empty);

        using var repository = await Repository.OpenAsync(new GitCliService(), temporary.Path);

        repository.Snapshot.Head.BranchName.Should().Be("main");
        repository.Snapshot.Status.Changes.Should().BeEmpty();
    });

    // "@{-1}" names "other" after the switch back to main.
    [Theory]
    [InlineData("feature/x", true)]
    [InlineData("bad name", false)]
    [InlineData("@{-1}", false)]
    [InlineData("HEAD", false)]
    [InlineData("Main", false)]
    public Task ValidateBranchNameAsync_WithName_ReturnsItsVerdict(string typedName, bool isValid) => UIThread.Run(async () =>
    {
        using var temporary = new TemporaryGitRepository();
        temporary.CommitFile("file.txt", "content");
        temporary.RunGit(["switch", "-c", "other"]);
        temporary.RunGit(["switch", "main"]);
        using var repository = await Repository.OpenAsync(new GitCliService(), temporary.Path);

        var refusal = await repository.ValidateBranchNameAsync(typedName);

        (refusal is null).Should().Be(isValid, refusal);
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
