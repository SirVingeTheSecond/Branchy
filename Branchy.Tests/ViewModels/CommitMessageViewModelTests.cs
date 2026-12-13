using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class CommitMessageViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new() { Answer = _ => true };
    private readonly TemporaryGitRepository _gitRepository = new();

    public void Dispose() => _gitRepository.Dispose();

    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "Adding a file")]
    public async Task CommitCommand_WithResult_KeepsTheMessageOnlyOnFailure(bool fails, string expectedMessage)
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.CommitMessage.Message = "Adding a file";
        _context.Git.NextFailure = fails ? new GitException("error: nothing to commit") : null;

        await workspace.CommitMessage.CommitCommand.ExecuteAsync(null);

        workspace.CommitMessage.Message.Should().Be(expectedMessage);
        _context.ErrorBanner.HasMessage.Should().Be(fails);
    }

    [Fact]
    public Task Message_AfterAMergeStopsOnAConflict_IsFilledFromMergeMsgWithoutComments() => UIThread.Run(async () =>
    {
        _gitRepository.CommitConflictingBranches();
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), _gitRepository.Path);
        _gitRepository.StopOnConflict(_gitRepository.Path, "merge", "other");

        await workspace.RefreshCommand.ExecuteAsync(null);
        await ViewModelTestContext.WaitUntilAsync(() => workspace.CommitMessage.Message.Length > 0);
        var filled = workspace.CommitMessage.Message;
        await workspace.OperationBanner.AbortCommand.ExecuteAsync(null);

        filled.Should().Be("Merge branch 'other'");
        workspace.CommitMessage.Message.Should().BeEmpty();
    });
}
