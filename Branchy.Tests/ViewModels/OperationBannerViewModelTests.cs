using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class OperationBannerViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new() { Answer = _ => true };
    private readonly TemporaryGitRepository _gitRepository = new();

    public void Dispose() => _gitRepository.Dispose();

    // A merge commits with the message box that the merge filled.
    [Theory]
    [InlineData(OperationInProgress.Merge)]
    [InlineData(OperationInProgress.Rebase)]
    [InlineData(OperationInProgress.CherryPick)]
    [InlineData(OperationInProgress.Revert)]
    public Task ContinueCommand_ForOperation_EndsIt(OperationInProgress operation) => UIThread.Run(async () =>
    {
        StopOnConflict(operation);
        _gitRepository.WriteFile("file.txt", "resolved");
        _gitRepository.RunGit(["add", "file.txt"]);
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), _gitRepository.Path);
        await ViewModelTestContext.WaitUntilAsync(() => operation != OperationInProgress.Merge || workspace.CommitMessage.Message.Length > 0);

        await workspace.OperationBanner.ContinueCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().BeNull();
        workspace.Repository.Snapshot.Head.OperationInProgress.Should().Be(OperationInProgress.None);
        _gitRepository.RunGit(["status", "--porcelain"]).Should().BeEmpty();
    });

    private void StopOnConflict(OperationInProgress operation)
    {
        _gitRepository.RunGit(["config", "core.autocrlf", "false"]);
        _gitRepository.CommitConflictingBranches();
        string[] arguments = operation switch
        {
            OperationInProgress.Merge => ["merge", "other"],
            OperationInProgress.Rebase => ["rebase", "other"],
            OperationInProgress.CherryPick => ["cherry-pick", "other"],
            OperationInProgress.Revert => ["revert", "--no-edit", "HEAD~1"],
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "No arrangement for this operation.")
        };
        _gitRepository.StopOnConflict(_gitRepository.Path, arguments);
    }
}
