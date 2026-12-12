using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class CommitViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task CommitCommand_WithASuccessfulCommit_ClearsTheMessage()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Commit.Message = "Adding a file";

        await workspace.Commit.CommitCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal("commit Adding a file");
        workspace.Commit.Message.Should().BeEmpty();
    }

    [Fact]
    public async Task CommitCommand_WithAFailingCommit_KeepsTheMessageAndShowsTheError()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Commit.Message = "Adding a file";
        _context.Git.NextFailure = new GitException("error: nothing to commit");

        await workspace.Commit.CommitCommand.ExecuteAsync(null);

        workspace.Commit.Message.Should().Be("Adding a file");
        _context.ErrorBanner.Message.Should().Be("Nothing to commit");
    }
}
