using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class BranchesViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeleteCommand_OnABranchNotFullyMerged_AsksBeforeForcing(bool forces) => UIThread.Run(async () =>
    {
        using var repository = new TemporaryGitRepository();
        repository.CommitFile("file.txt", "content");
        repository.RunGit(["switch", "-c", "topic"]);
        repository.CommitFile("topic.txt", "content");
        repository.RunGit(["switch", "main"]);
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), repository.Path);
        _context.Answer = confirmation => confirmation.ActionLabel == "Delete" || forces;
        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.Name == "topic");

        await workspace.Branches.DeleteCommand.ExecuteAsync(null);

        _context.Confirmations.Select(confirmation => confirmation.ActionLabel).Should().Equal("Delete", "Delete anyway");
        workspace.Branches.Branches.Any(row => row.Branch.Name == "topic").Should().Be(!forces);
        _context.ErrorBanner.HasMessage.Should().BeFalse();
    });
}
