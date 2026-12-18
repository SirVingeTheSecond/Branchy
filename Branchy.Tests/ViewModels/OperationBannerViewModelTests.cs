using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class OperationBannerViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new() { Answer = _ => true };
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    // A merge commits with the message box that the merge filled.
    [Theory]
    [InlineData(OperationInProgress.Merge)]
    [InlineData(OperationInProgress.Rebase)]
    [InlineData(OperationInProgress.CherryPick)]
    [InlineData(OperationInProgress.Revert)]
    public Task ContinueCommand_ForOperation_EndsIt(OperationInProgress operation) => UiThread.Run(async () =>
    {
        StopOnConflict(operation);
        _repository.WriteFile("file.txt", "resolved");
        _repository.RunGit(["add", "file.txt"]);
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), _repository.Path);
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
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), _repository.Path);
        _repository.StopOnConflict(_repository.Path, "merge", "other");

        await workspace.RefreshCommand.ExecuteAsync(null);
        await WaitUntilAsync(() => workspace.Commit.Message.Length > 0);
        var filled = workspace.Commit.Message;
        await workspace.OperationBanner.AbortCommand.ExecuteAsync(null);

        filled.Should().Be("Merge branch 'other'");
        workspace.Commit.Message.Should().BeEmpty();
    });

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
}
