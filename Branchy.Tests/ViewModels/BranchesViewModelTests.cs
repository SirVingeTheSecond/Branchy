using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class BranchesViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    // The branch other changes the line of file.txt that main changes too.
    // The answer to the question is no.
    [Theory]
    [InlineData("conflict", "Merging other into main stops on conflicts in 1 file: file.txt. Merge anyway?", null)]
    [InlineData("unrelated histories", null, "Refusing to merge unrelated histories")]
    public Task MergeCommand_WithPredictedConflicts_AsksFirst(string arrangement, string? expectedQuestion, string? expectedError) => UIThread.Run(async () =>
    {
        using var temp = new TemporaryGitRepository();
        temp.CommitConflictingBranches();
        if (arrangement == "unrelated histories")
        {
            temp.RunGit(["switch", "--quiet", "--orphan", "other-root"]);
            temp.CommitFile("root.txt", "root");
            temp.RunGit(["switch", "--quiet", "main"]);
            temp.RunGit(["branch", "--quiet", "--force", "other", "other-root"]);
        }

        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), temp.Path);
        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.Name == "other");

        await workspace.Branches.MergeCommand.ExecuteAsync(null);

        _context.Confirmations.Select(confirmation => confirmation.Question).Should().Equal(expectedQuestion is null ? [] : [expectedQuestion]);
        workspace.Repository.Snapshot.Head.OperationInProgress.Should().Be(OperationInProgress.None);
        _context.ErrorBanner.Message.Should().Be(expectedError);
    });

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

    // A local branch named "origin/feature" has the same short name as the remote branch until git adds "heads/" to it.
    [Theory]
    [InlineData("refs/heads/feature")]
    [InlineData("refs/remotes/origin/feature")]
    [InlineData("refs/heads/origin/feature")]
    public Task DeleteCommand_OnRowBesideBranchesOfTheSameName_DeletesOnlyThatBranch(string deletedFullName) => UIThread.Run(async () =>
    {
        using var remote = new TemporaryGitRepository(isBare: true);
        using var repository = new TemporaryGitRepository();
        repository.RunGit(["remote", "add", "origin", remote.Path]);
        repository.CommitFile("file.txt", "content");
        repository.RunGit(["push", "origin", "main", "main:feature"]);
        repository.RunGit(["branch", "feature"]);
        repository.RunGit(["branch", "origin/feature"]);
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), repository.Path);
        var fullNamesBefore = workspace.Branches.Branches.Select(row => row.Branch.FullName).ToList();
        _context.Answer = _ => true;
        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.FullName == deletedFullName);

        await workspace.Branches.DeleteCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().BeNull();
        workspace.Branches.Branches.Select(row => row.Branch.FullName).Should().Equal(fullNamesBefore.Where(fullName => fullName != deletedFullName));
    });
}
