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
}
