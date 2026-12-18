using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class OperationBannerViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new();
    private readonly TempGitRepository _repository = new();
    private readonly List<TempGitRepository> _remotes = [];

    public void Dispose()
    {
        _repository.Dispose();
        _remotes.ForEach(remote => remote.Dispose());
    }

    [Fact]
    public Task OperationBanner_AfterAPullStopsOnAConflict_ShowsTheMergedBranchAndTheCount() => UiThread.Run(async () =>
    {
        _repository.CommitConflictingBranches();
        var remote = new TempGitRepository(isBare: true);
        _remotes.Add(remote);
        _repository.MoveOtherToOriginMain(remote);
        using var workspace = await OpenWorkspaceAsync();

        await workspace.PullCommand.ExecuteAsync(null);

        workspace.OperationBanner.Text.Should().Be("Merging origin/main into main: 1 conflict");
        _context.ErrorBanner.Message.Should().BeNull();
    });

    [Theory]
    [InlineData(OperationInProgress.Merge)]
    [InlineData(OperationInProgress.Rebase)]
    [InlineData(OperationInProgress.CherryPick)]
    [InlineData(OperationInProgress.Revert)]
    public Task Abort_ForOperation_EndsIt(OperationInProgress operation) => UiThread.Run(async () =>
    {
        StopOnConflict(operation);
        using var workspace = await OpenWorkspaceAsync();
        workspace.OperationBanner.HasOperation.Should().BeTrue();

        await workspace.OperationBanner.AbortCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().BeNull();
        workspace.Repository.Snapshot.Head.OperationInProgress.Should().Be(OperationInProgress.None);
        workspace.Changes.IsClean.Should().BeTrue();
    });

    // The conflict is resolved by staging the version of main.
    // A merge commits with the message box that the merge filled.
    [Theory]
    [InlineData(OperationInProgress.Merge)]
    [InlineData(OperationInProgress.Rebase)]
    [InlineData(OperationInProgress.CherryPick)]
    [InlineData(OperationInProgress.Revert)]
    public Task Continue_ForOperation_EndsIt(OperationInProgress operation) => UiThread.Run(async () =>
    {
        StopOnConflict(operation);
        _repository.WriteFile("file.txt", "resolved");
        _repository.RunGit(["add", "file.txt"]);
        using var workspace = await OpenWorkspaceAsync();
        await WaitUntilAsync(() => operation != OperationInProgress.Merge || workspace.Commit.Message.Length > 0);

        await workspace.OperationBanner.ContinueCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().BeNull();
        workspace.Repository.Snapshot.Head.OperationInProgress.Should().Be(OperationInProgress.None);
        _repository.RunGit(["status", "--porcelain"]).Should().BeEmpty();
    });

    [Fact]
    public Task CommitMessage_AfterAMergeStopsOnAConflict_IsFilledFromMergeMsgWithoutComments() => UiThread.Run(async () =>
    {
        _repository.CommitConflictingBranches();
        using var workspace = await OpenWorkspaceAsync();
        _repository.StopOnConflict(_repository.Path, "merge", "other");

        await workspace.RefreshCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => workspace.Commit.Message.Length > 0);
        var filled = workspace.Commit.Message;
        await workspace.OperationBanner.AbortCommand.ExecuteAsync(null);

        filled.Should().Be("Merge branch 'other'");
        workspace.Commit.Message.Should().BeEmpty();
    });

    [Theory]
    [InlineData(OperationInProgress.Merge)]
    [InlineData(OperationInProgress.Rebase)]
    public async Task ContinueCommand_WithAConflictLeft_IsDisabled(OperationInProgress operation)
    {
        var mergeSourceName = operation == OperationInProgress.Merge ? "other" : null;
        _context.Git.Head = new RepositoryHead("main", "1a2b3c4d", operation, mergeSourceName);
        _context.Git.Status = _context.Git.Status with
        {
            Changes = [new FileChange("file.txt", FileChangeKind.Conflicted, IsStaged: false, Conflict: ConflictKind.BothModified)]
        };
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Commit.Message = "Merge branch 'other'";

        workspace.OperationBanner.ContinueCommand.CanExecute(null).Should().BeFalse();
        workspace.Commit.CommitCommand.CanExecute(null).Should().BeFalse();
        workspace.OperationBanner.ContinueToolTip.Should().Be("Resolve the conflicts first.");
    }

    private void StopOnConflict(OperationInProgress operation)
    {
        _repository.RunGit(["config", "core.autocrlf", "false"]);
        _repository.CommitConflictingBranches();
        string[] arguments = operation switch
        {
            OperationInProgress.Merge => ["merge", "other"],
            OperationInProgress.Rebase => ["rebase", "other"],
            OperationInProgress.CherryPick => ["cherry-pick", "other"],
            OperationInProgress.Revert => ["revert", "--no-edit", "HEAD~1"],
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "No arrangement for this operation.")
        };
        _repository.StopOnConflict(_repository.Path, arguments);
    }

    // The message box reads MERGE_MSG after the head read that found the merge.
    // The diff of the first conflict is read after the workspace opens.
    // A diff read that runs while an abort rewrites the file fails and fills the error banner.
    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private async Task<WorkspaceViewModel> OpenWorkspaceAsync()
    {
        return new WorkspaceViewModel(
            await Repository.OpenAsync(new GitCliService(), _repository.Path),
            _context.FileWatcher,
            _context.Dialogs with { Confirm = _ => Task.FromResult(true) },
            TimeProvider.System,
            _context.ErrorBanner);
    }
}
