using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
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
    public Task RunAsync_WithAConflict_PublishesTheStatusAndThrowsOnlyWithoutAnOperationInProgress(OperationInProgress operation, bool throws) => UiThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var conflictedStatus = _git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Conflicted, IsStaged: false)] };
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
    public Task RunAsync_WhileAnotherOperationRuns_WaitsOnlyWhenTheyShareALock(string running, string next, bool waits) => UiThread.Run(async () =>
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
    public Task IsBusy_AfterAStageFinishesWhileAPushRuns_StaysTrue() => UiThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var holdPush = HoldNextCommand();
        var push = repository.RunAsync(GitOperation.Push, TestContext.Current.CancellationToken);

        await repository.RunAsync(GitOperation.Stage(UntrackedFile), TestContext.Current.CancellationToken);
        var isBusyWhilePushRuns = repository.IsBusy;
        holdPush.SetResult();
        await push;

        isBusyWhilePushRuns.Should().BeTrue();
    });

    [Fact]
    public async Task RunAsync_WithAPushThatReportsAStep_KeepsTheStepThroughAStageUntilThePushEnds()
    {
        var repository = await OpenAsync();
        var step = new GitProgress("Writing objects", 50);
        _git.NextProgress = step;
        var holdPush = HoldNextCommand();

        var push = repository.RunAsync(GitOperation.Push, TestContext.Current.CancellationToken);
        await repository.RunAsync(GitOperation.Stage(UntrackedFile), TestContext.Current.CancellationToken);
        var progressWhilePushRuns = repository.Progress;
        holdPush.SetResult();
        await push;

        progressWhilePushRuns.Should().Be(new OperationProgress(GitOperation.Push.Name, step));
        repository.Progress.Should().BeNull();
    }

    [Fact]
    public Task RunAsync_CancelledWhileWaitingForTheIndexLock_ReleasesTheRemoteLock() => UiThread.Run(async () =>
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

    // "@{-1}" names "other" after the switch back to main.
    [Theory]
    [InlineData("feature/x", true)]
    [InlineData("topic", true)]
    [InlineData("bad name", false)]
    [InlineData("a..b", false)]
    [InlineData("x.lock", false)]
    [InlineData("-x", false)]
    [InlineData("@{-1}", false)]
    [InlineData("HEAD", false)]
    [InlineData("Main", false)]
    public Task ValidateBranchNameAsync_WithName_ReturnsItsVerdict(string typedName, bool isValid) => UiThread.Run(async () =>
    {
        using var temporary = new TempGitRepository();
        temporary.CommitFile("file.txt", "content");
        temporary.RunGit(["switch", "-c", "other"]);
        temporary.RunGit(["switch", "main"]);
        using var repository = await Repository.OpenAsync(new GitCliService(), temporary.Path);

        var refusal = await repository.ValidateBranchNameAsync(typedName);

        (refusal is null).Should().Be(isValid, refusal);
    });

    [Fact]
    public Task OpenAsync_WithAGitOlderThanTheMinimum_RefusesToOpen() => UiThread.Run(async () =>
    {
        _git.Version = new Version(2, 40, 1);

        var open = OpenAsync;

        await open.Should().ThrowAsync<NotSupportedException>();
    });

    [Fact]
    public Task GetDiffAsync_WhileAWriteRuns_ReturnsWithoutWaiting() => UiThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var holdPush = HoldNextCommand();
        _git.Diff = "diff";
        var push = repository.RunAsync(GitOperation.Push, TestContext.Current.CancellationToken);

        var diff = await repository.GetDiffAsync(new DiffSource.WorkingTreeFile(new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false)), CancellationToken.None);
        holdPush.SetResult();
        await push;

        diff.Text.Should().Be("diff");
    });

    [Fact]
    public Task RefreshAsync_WithASlowerEarlierStatus_KeepsTheLaterStatus() => UiThread.Run(async () =>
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
    });

    // The status changes while the drop runs and only a read of the status would show it.
    [Fact]
    public Task RunAsync_WithAStashDrop_ReadsOnlyStashes() => UiThread.Run(async () =>
    {
        var stash = new StashEntry(0, "1a2b3c4", DateTimeOffset.UnixEpoch, "On main: half done");
        _git.Stashes = [stash];
        var repository = await OpenAsync();
        var statusBefore = repository.Snapshot.Status;
        var holdDrop = HoldNextCommand();

        var drop = repository.RunAsync(GitOperation.DropStash(stash), TestContext.Current.CancellationToken);
        _git.Stashes = [];
        _git.Status = statusBefore with { Changes = [UntrackedFile] };
        holdDrop.SetResult();
        await drop;

        repository.Snapshot.Stashes.Should().BeEmpty();
        repository.Snapshot.Status.Should().Be(statusBefore);
    });

    // A stage reads the status again when it ends.
    // Creating a branch reads only the branches and the head again.
    [Theory]
    [InlineData("stage", false)]
    [InlineData("create branch", true)]
    public Task RefreshAsync_WithAStatusThatFailsDuringAWrite_ThrowsOnlyWhenNoStatusReadFollows(string write, bool throws) => UiThread.Run(async () =>
    {
        var repository = await OpenAsync();
        var operation = write == "stage" ? GitOperation.Stage(UntrackedFile) : GitOperation.CreateBranch("topic", Repository.HeadRevision);
        var heldWrite = HoldNextCommand();
        var running = repository.RunAsync(operation, TestContext.Current.CancellationToken);
        var failingStatus = new TaskCompletionSource<RepositoryStatus>();
        _git.HoldNextStatus = failingStatus;
        var refresh = repository.RefreshAsync();

        failingStatus.SetException(new GitException("fatal: unable to read the index"));
        var failure = await Record.ExceptionAsync(() => refresh);
        heldWrite.SetResult();
        await running;

        (failure is GitException).Should().Be(throws);
    });

    [Fact]
    public Task OpenAsync_RefreshesTheIndex() => UiThread.Run(async () =>
    {
        await OpenAsync();

        _git.IndexRefreshes.Should().Be(1);
    });

    [Fact]
    public Task OpenAsync_WithTheIndexLockedByAnotherGit_OpensTheRepository() => UiThread.Run(async () =>
    {
        _git.NextIndexRefreshFailure = new GitException("fatal: Unable to create 'C:/repo/.git/index.lock': File exists.");

        var repository = await OpenAsync();

        repository.Path.Should().Be("repo");
    });

    [Fact]
    public Task GetDiffAsync_WithAStagedChange_ReadsTheStagedDiff() => UiThread.Run(async () =>
    {
        _git.StagedDiff = "staged";
        var repository = await OpenAsync();

        var diff = await repository.GetDiffAsync(new DiffSource.WorkingTreeFile(UntrackedFile with { IsStaged = true }), TestContext.Current.CancellationToken);

        diff.Text.Should().Be("staged");
    });

    [Fact]
    public Task CommandLogged_WithACommandOfAnotherRepository_IsNotRaised() => UiThread.Run(async () =>
    {
        using var repository = await OpenAsync();
        var logged = new List<GitCommandRecord>();
        repository.CommandLogged += logged.Add;
        var ownCommand = new GitCommandRecord(repository.Path, "git add -- a.txt", DateTimeOffset.Now, 0, string.Empty);

        _git.Log(ownCommand);
        _git.Log(ownCommand with { WorkingDirectory = "other repo" });

        logged.Should().Equal(ownCommand);
    });

    private Task<Repository> OpenAsync() => Repository.OpenAsync(_git, "repo");

    private TaskCompletionSource HoldNextCommand()
    {
        var hold = new TaskCompletionSource();
        _git.HoldNextCommand = hold;
        return hold;
    }
}
