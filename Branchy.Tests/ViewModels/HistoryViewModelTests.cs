using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Services;
using Branchy.Tests.Views;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class HistoryViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public Task History_WithSlowerEarlierLoad_ShowsOnlyTheLaterLoad() => UiThread.Run(async () =>
    {
        _context.Git.Commits = [CommitOf("old")];
        var slowFirstLoad = new TaskCompletionSource();
        _context.Git.HoldNextLog = slowFirstLoad;
        using var workspace = await _context.OpenWorkspaceAsync();
        var firstLoad = workspace.History.LatestLoad;

        _context.Git.Commits = [CommitOf("new")];
        _context.Git.Head = _context.Git.Head with { CommitId = "new" };
        await workspace.RefreshCommand.ExecuteAsync(null);
        slowFirstLoad.SetResult();
        await firstLoad;
        await workspace.History.LatestLoad;

        workspace.History.Rows.Select(row => row.Commit.Id).Should().Equal("new");
    });

    // The log fails after one commit more than the first page.
    // The selected commit of the open is not in the new log.
    // Only the end of the load can then show its rows.
    [Fact]
    public async Task History_AfterALogFailure_KeepsTheLoadedRowsAndShowsTheError()
    {
        _context.Git.Commits = [CommitOf("old")];
        _context.Git.Head = _context.Git.Head with { CommitId = "old" };
        using var workspace = await _context.OpenWorkspaceAsync();
        await workspace.History.LatestLoad;
        _context.Git.Commits = [.. Enumerable.Range(0, CommitPager.FirstPageSize + 1).Select(id => CommitOf($"{id}"))];
        _context.Git.NextLogFailure = new TimeoutException("git log did not finish within 30 seconds.");

        _context.Git.Head = _context.Git.Head with { CommitId = "0" };
        await workspace.RefreshCommand.ExecuteAsync(null);
        await workspace.History.LatestLoad;

        workspace.History.Rows.Should().HaveCount(CommitPager.FirstPageSize);
        _context.ErrorBanner.Message.Should().Contain("did not finish");
    }

    // The dispatcher of the headless session is the UI thread as in the app.
    // The push moves only origin/main.
    [Fact]
    public Task History_AfterStageCommitAndPush_ReloadsOnlyAfterTheCommitAndThePush() =>
        HeadlessTestApp.Session.Dispatch(
            async () =>
            {
                using var remote = new TempGitRepository(isBare: true);
                using var local = new TempGitRepository();
                local.CommitFile("first.txt", "content");
                local.RunGit(["remote", "add", "origin", remote.Path]);
                local.RunGit(["push", "--set-upstream", "origin", "main"]);
                using var repository = await Repository.OpenAsync(new GitCliService(), local.Path);
                using var history = new HistoryViewModel(repository, TimeProvider.System, _context.ErrorBanner);
                await history.LatestLoad;
                var commitAfterOpen = history.Rows[^1].Commit;

                local.WriteFile("second.txt", "content");
                await repository.RunAsync(GitOperation.StageAll);
                await history.LatestLoad;
                var commitAfterStage = history.Rows[^1].Commit;
                await repository.RunAsync(GitOperation.Commit("Adding second.txt"));
                await history.LatestLoad;
                var labelsAfterCommit = LabelsOfTheFirstRow(history);
                await repository.RunAsync(GitOperation.Push);
                await history.LatestLoad;

                _context.ErrorBanner.Message.Should().BeNull();
                commitAfterStage.Should().BeSameAs(commitAfterOpen);
                labelsAfterCommit.Should().Equal("main");
                LabelsOfTheFirstRow(history).Should().Equal("main", "origin/main");
                return true;
            },
            CancellationToken.None);

    // The commit adds one commit on top of a linear history.
    [Fact]
    public async Task History_AfterReload_KeepsTheSelectedCommit()
    {
        IReadOnlyList<Commit> history = [.. Enumerable.Range(0, 5_000).Select(id => CommitOf($"{id}"))];
        _context.Git.Commits = history;
        _context.Git.Head = _context.Git.Head with { CommitId = "0" };
        using var workspace = await _context.OpenWorkspaceAsync();
        await workspace.History.LatestLoad;
        var selected = workspace.History.Rows[3_000];
        workspace.History.SelectedRow = selected;

        _context.Git.Commits = [CommitOf("new"), .. history];
        _context.Git.Head = _context.Git.Head with { CommitId = "new" };
        await workspace.Repository.RunAsync(GitOperation.Commit("New"), TestContext.Current.CancellationToken);
        await workspace.History.LatestLoad;

        workspace.History.SelectedRow!.Commit.Should().BeSameAs(selected.Commit);
        workspace.History.Rows.IndexOf(workspace.History.SelectedRow).Should().Be(3_001);
    }

    // The first page of the reload brings the new commit and the old commits 0 to 98.
    // The log then keeps running.
    [Fact]
    public async Task History_AfterSelectingAnArrivedCommitDuringAReload_ShowsTheReloadAtOnce()
    {
        IReadOnlyList<Commit> history = [.. Enumerable.Range(0, 2 * CommitPager.FirstPageSize).Select(id => CommitOf($"{id}"))];
        _context.Git.Commits = history;
        _context.Git.Head = _context.Git.Head with { CommitId = "0" };
        using var workspace = await _context.OpenWorkspaceAsync();
        await workspace.History.LatestLoad;
        var oldRows = workspace.History.Rows;
        workspace.History.SelectedRow = oldRows[^1];
        var runningLog = new TaskCompletionSource();
        _context.Git.HoldNextLogEnd = runningLog;
        _context.Git.Commits = [CommitOf("new"), .. history];
        _context.Git.Head = _context.Git.Head with { CommitId = "new" };
        _ = workspace.Repository.RunAsync(GitOperation.Commit("New"), TestContext.Current.CancellationToken);
        var rowsBeforeTheSelection = workspace.History.Rows;

        workspace.History.SelectedRow = oldRows[1];
        var rowsAfterTheSelection = workspace.History.Rows;
        runningLog.SetResult();
        await workspace.History.LatestLoad;

        rowsBeforeTheSelection.Should().BeSameAs(oldRows);
        rowsAfterTheSelection[0].Commit.Id.Should().Be("new");
        workspace.History.SelectedRow!.Commit.Id.Should().Be("1");
    }

    // The fake answers the status read before the HEAD read.
    // The working tree row is therefore gone before the new commit is loaded.
    [Fact]
    public async Task History_AfterCommitOfTheSelectedWorkingTree_SelectsTheNewHeadUntilTheTreeTurnsDirty()
    {
        var dirty = _context.Git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Modified, IsStaged: true)] };
        _context.Git.Commits = [CommitOf("old")];
        _context.Git.Head = _context.Git.Head with { CommitId = "old" };
        _context.Git.Status = dirty;
        using var workspace = await _context.OpenWorkspaceAsync();
        await workspace.History.LatestLoad;
        var history = workspace.History;

        _context.Git.Commits = [CommitOf("new"), CommitOf("old")];
        _context.Git.Head = _context.Git.Head with { CommitId = "new" };
        _context.Git.Status = dirty with { Changes = [] };
        await workspace.Repository.RunAsync(GitOperation.Commit("New"), TestContext.Current.CancellationToken);
        await history.LatestLoad;
        var selectedAfterCommit = history.SelectedRow!.Commit.Id;
        _context.Git.Status = dirty;
        await workspace.RefreshCommand.ExecuteAsync(null);
        await history.LatestLoad;

        selectedAfterCommit.Should().Be("new");
        history.SelectedRow.Should().BeSameAs(history.Rows[0]);
        history.SelectedRow!.Commit.IsWorkingTree.Should().BeTrue();
    }

    // The working tree turns dirty and clean again.
    [Fact]
    public async Task History_AfterTheTreeTurnsDirty_AddsTheWorkingTreeRowWithoutRunningGitLog()
    {
        _context.Git.Commits = [CommitOf("head")];
        _context.Git.Head = _context.Git.Head with { CommitId = "head" };
        using var workspace = await _context.OpenWorkspaceAsync();
        await workspace.History.LatestLoad;
        var history = workspace.History;
        var logReadsAfterOpen = _context.Git.LogReads;

        _context.Git.Status = _context.Git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false)] };
        await workspace.RefreshCommand.ExecuteAsync(null);
        await history.LatestLoad;
        var dirtyRows = history.Rows.Select(row => row.Graph.DotKind).ToList();
        _context.Git.Status = _context.Git.Status with { Changes = [] };
        await workspace.RefreshCommand.ExecuteAsync(null);
        await history.LatestLoad;

        dirtyRows.Should().Equal(GraphDotKind.WorkingTree, GraphDotKind.Head);
        history.Rows.Select(row => row.Graph.DotKind).Should().Equal(GraphDotKind.Head);
        _context.Git.LogReads.Should().Be(logReadsAfterOpen);
    }

    // The file is staged on a branch without a commit.
    [Theory]
    [InlineData(false, new string[0])]
    [InlineData(true, new[] { "Adding main.txt" })]
    public Task History_OnUnbornBranch_ShowsTheWorkingTreeFirst(bool besideABranchWithCommits, string[] expectedCommits) => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        if (besideABranchWithCommits)
        {
            repository.CommitFile("main.txt", "content");
            repository.RunGit(["switch", "--orphan", "unborn"]);
        }

        repository.WriteFile("staged.txt", "content");
        repository.RunGit(["add", "staged.txt"]);
        using var workspace = new WorkspaceViewModel(
            await Repository.OpenAsync(new GitCliService(), repository.Path), new FakeFileWatcherService(), _context.Dialogs, TimeProvider.System, _context.ErrorBanner);

        await workspace.History.LatestLoad;

        _context.ErrorBanner.Message.Should().BeNull();
        workspace.History.Rows.Select(row => row.Commit.Subject).Should().Equal(["Uncommitted changes", .. expectedCommits]);
    });

    private static Commit CommitOf(string id) => new(id, id, [], "Author", DateTimeOffset.UnixEpoch, "Subject", []);

    private static IEnumerable<string> LabelsOfTheFirstRow(HistoryViewModel history) =>
        history.Rows[0].Commit.Labels.Select(label => label.Name);
}
