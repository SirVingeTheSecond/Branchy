using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class WorkspaceViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task SetWindowActive_AfterBeingInactive_RefreshesTheIndexOnTheNextRefreshOnly()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var indexRefreshesAfterOpen = _context.Git.IndexRefreshes;
        workspace.SetWindowActive(false);
        workspace.SetWindowActive(true);

        await workspace.RefreshCommand.ExecuteAsync(null);
        await workspace.RefreshCommand.ExecuteAsync(null);

        (_context.Git.IndexRefreshes - indexRefreshesAfterOpen).Should().Be(1);
    }

    [Theory]
    [InlineData("push")]
    [InlineData("fetch")]
    [InlineData("delete remote branch")]
    public Task CancelRemoteCommand_WhileARemoteCommandRuns_StopsItWithoutAnError(string remoteCommand) => UiThread.Run(async () =>
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Remote("origin", "topic")];
        using var workspace = await _context.OpenWorkspaceAsync();
        _context.Git.HoldNextCommand = new TaskCompletionSource();
        var running = remoteCommand switch
        {
            "push" => workspace.PushCommand.ExecuteAsync(null),
            "fetch" => workspace.FetchCommand.ExecuteAsync(null),
            _ => workspace.Branches.DeleteRemoteBranchCommand.ExecuteAsync(workspace.Branches.Branches[1].Branch)
        };

        workspace.CancelRemoteCommand.Execute(null);
        await running.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        workspace.IsRemoteRunning.Should().BeFalse();
        _context.ErrorBanner.HasMessage.Should().BeFalse();
    });

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, true)]
    public Task StatusText_WhileALocalOperationRuns_AppearsOnlyAfterTheDelay(int millisecondsAfterTheDelay, bool shows) => UiThread.Run(async () =>
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var holdStage = new TaskCompletionSource();
        _context.Git.HoldNextCommand = holdStage;
        var stage = workspace.Changes.StageAllCommand.ExecuteAsync(null);

        _context.Time.Advance(DelayedStatus.Delay + TimeSpan.FromMilliseconds(millisecondsAfterTheDelay));
        var textWhileRunning = workspace.StatusText;
        holdStage.SetResult();
        await stage;

        (textWhileRunning.Length > 0).Should().Be(shows);
        workspace.StatusText.Should().BeEmpty();
    });

    [Fact]
    public async Task StatusText_WithAPushThatReportsAStep_ShowsItAtOnceWithItsPercentage()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        _context.Git.NextProgress = new GitProgress("Writing objects", 45);
        var holdPush = new TaskCompletionSource();
        _context.Git.HoldNextCommand = holdPush;

        var push = workspace.PushCommand.ExecuteAsync(null);
        var textWhileRunning = workspace.StatusText;
        var percentWhileRunning = workspace.ProgressPercent;
        holdPush.SetResult();
        await push;

        textWhileRunning.Should().Contain("Writing objects");
        percentWhileRunning.Should().Be(45);
    }

    [Fact]
    public Task PullCommand_WhileItRuns_PausesTheWatcher() => UiThread.Run(async () =>
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var holdPull = new TaskCompletionSource();
        _context.Git.HoldNextCommand = holdPull;

        var pull = workspace.PullCommand.ExecuteAsync(null);
        var pausedWhileRunning = _context.FileWatcher.IsPaused;
        holdPull.SetResult();
        await pull;

        pausedWhileRunning.Should().BeTrue();
        _context.FileWatcher.IsPaused.Should().BeFalse();
    });

    [Fact]
    public async Task UnstagedChanges_AfterTheFileWatcherReportsAChange_ListsTheNewFile()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        _context.Git.Status = _context.Git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Untracked, IsStaged: false)] };

        _context.FileWatcher.RaiseChanged();

        workspace.Changes.UnstagedChanges.Select(change => change.Path).Should().Equal("file.txt");
    }

    // The real git and the real watcher stand for a user who merges in a terminal while Branchy shows the repository.
    [Fact]
    public Task OperationInProgressText_AfterAMergeInATerminalStopsOnAConflict_ShowsMergingBesideTheBranch() => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        repository.CommitConflictingBranches();
        using var watcher = new FileWatcherService();
        using var workspace = new WorkspaceViewModel(
            await Repository.OpenAsync(new GitCliService(), repository.Path),
            watcher,
            _context.Dialogs,
            TimeProvider.System,
            _context.ErrorBanner);
        var shown = new TaskCompletionSource();
        workspace.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(WorkspaceViewModel.OperationInProgressText) && workspace.OperationInProgressText.Length > 0)
            {
                shown.TrySetResult();
            }
        };

        repository.StopOnConflict(repository.Path, "merge", "other");

        await shown.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        workspace.OperationInProgressText.Should().Be("Merging");
        workspace.BranchText.Should().StartWith("main ");
    });
}
