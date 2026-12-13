using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Services;
using Branchy.Tests.Views;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class HistoryViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task History_WithSlowerEarlierLoad_ShowsOnlyTheLaterLoad()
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
    }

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
    public async Task History_OnUnbornBranch_ShowsTheWorkingTreeFirst(bool besideABranchWithCommits, string[] expectedCommits)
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
    }

    private static Commit CommitOf(string id) => new(id, id, [], "Author", DateTimeOffset.UnixEpoch, "Subject", []);

    private static IEnumerable<string> LabelsOfTheFirstRow(HistoryViewModel history) =>
        history.Rows[0].Commit.Labels.Select(label => label.Name);
}
