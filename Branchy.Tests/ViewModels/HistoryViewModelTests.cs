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

    private static Commit CommitOf(string id) => new(id, id, [], "Author", DateTimeOffset.UnixEpoch, "Subject", []);

    private static IEnumerable<string> LabelsOfTheFirstRow(HistoryViewModel history) =>
        history.Rows[0].Commit.Labels.Select(label => label.Name);
}
