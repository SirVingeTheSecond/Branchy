using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class BranchesViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task SwitchCommand_WithAnotherBranch_KeepsTheShownBranchesAndMovesTheCurrentMarker()
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Local("feature")];
        using var workspace = await _context.OpenWorkspaceAsync();
        var branches = workspace.Branches;
        var shownBefore = branches.Branches.ToList();
        branches.SelectedBranch = branches.Branches[1];
        _context.Git.Branches = [TestBranch.Local("main"), TestBranch.Local("feature", isCurrent: true)];

        await branches.SwitchCommand.ExecuteAsync(null);

        branches.Branches.Should().Equal(shownBefore);
        branches.Branches.Select(row => row.Branch.IsCurrent).Should().Equal(false, true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SwitchCommand_WithTheCurrentBranchOrItsRemoteBranchSelected_CannotExecute(int selectedRow)
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Remote("origin", "main")];
        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Branches.SelectedBranch = workspace.Branches.Branches[selectedRow];

        workspace.Branches.SwitchCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task SwitchCommand_WithARemoteBranch_SwitchesToItsLocalName()
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Remote("upstream", "feature")];
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Branches.SelectedBranch = workspace.Branches.Branches[1];

        await workspace.Branches.SwitchCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal("switch feature");
    }

    // The branches are main, the current one, its remote branch origin/main and feature.
    [Theory]
    [InlineData("main", "1a2b3c4d", OperationInProgress.None, false)]
    [InlineData("feature", "1a2b3c4d", OperationInProgress.None, true)]
    [InlineData("origin/main", "1a2b3c4d", OperationInProgress.None, true)]
    [InlineData("feature", null, OperationInProgress.None, false)]
    [InlineData("feature", "1a2b3c4d", OperationInProgress.Rebase, false)]
    public async Task MergeCommand_ForSelection_IsEnabledOnlyForAnotherBranch(string selected, string? commitId, OperationInProgress operation, bool isEnabled)
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Local("feature"), TestBranch.Remote("origin", "main")];
        _context.Git.Head = new RepositoryHead("main", commitId, operation);
        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.Name == selected);

        workspace.Branches.MergeCommand.CanExecute(null).Should().Be(isEnabled);
    }

    // The branch other changes the line of file.txt that main changes too.
    // The answer to the question is the first argument.
    [Theory]
    [InlineData("conflict", false, "Merging other into main stops on conflicts in 1 file: file.txt. Merge anyway?", OperationInProgress.None, null)]
    [InlineData("conflict", true, "Merging other into main stops on conflicts in 1 file: file.txt. Merge anyway?", OperationInProgress.Merge, null)]
    [InlineData("conflict with file.txt changed", true, "Merging other into main stops on conflicts in 1 file: file.txt. Merge anyway?", OperationInProgress.None, "Local changes would be overwritten.*")]
    [InlineData("unrelated histories", true, null, OperationInProgress.None, "Refusing to merge unrelated histories")]
    public Task Merge_WithPredictedConflicts_AsksFirst(
        string arrangement,
        bool confirms,
        string? expectedQuestion,
        OperationInProgress expectedOperation,
        string? expectedMessage) => UiThread.Run(async () =>
    {
        using var temp = new TempGitRepository();
        temp.CommitConflictingBranches();
        if (arrangement == "conflict with file.txt changed")
        {
            temp.WriteFile("file.txt", "changed");
        }
        else if (arrangement == "unrelated histories")
        {
            temp.RunGit(["switch", "--quiet", "--orphan", "other-root"]);
            temp.CommitFile("root.txt", "root");
            temp.RunGit(["switch", "--quiet", "main"]);
            temp.RunGit(["branch", "--quiet", "--force", "other", "other-root"]);
        }

        using var repository = await Repository.OpenAsync(new GitCliService(), temp.Path);
        var questions = new List<string>();
        using var branches = new BranchesViewModel(
            repository,
            confirmation =>
            {
                questions.Add(confirmation.Question);
                return Task.FromResult(confirms);
            },
            (_, _) => Task.CompletedTask,
            _context.ErrorBanner);
        branches.SelectedBranch = branches.Branches.Single(row => row.Branch.Name == "other");

        await branches.MergeCommand.ExecuteAsync(null);

        questions.Should().Equal(expectedQuestion is null ? [] : [expectedQuestion]);
        repository.Snapshot.Head.OperationInProgress.Should().Be(expectedOperation);
        if (expectedMessage is null)
        {
            _context.ErrorBanner.Message.Should().BeNull();
        }
        else
        {
            _context.ErrorBanner.Message.Should().Match(expectedMessage);
        }
    });

    [Fact]
    public async Task Refresh_WithANewBranch_KeepsTheSelectedBranch()
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Local("feature")];
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Branches.SelectedBranch = workspace.Branches.Branches[1];
        _context.Git.Branches = [.. _context.Git.Branches, TestBranch.Local("fix")];

        await workspace.RefreshCommand.ExecuteAsync(null);

        workspace.Branches.SelectedBranch.Should().BeSameAs(workspace.Branches.Branches.Single(row => row.Branch.Name == "feature"));
    }

    [Fact]
    public async Task NewBranchCommand_OnUnbornBranch_IsDisabled()
    {
        _context.Git.Branches = [];
        _context.Git.Head = _context.Git.Head with { CommitId = null };
        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Branches.NewBranchCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task RenameCommand_OnARemoteBranch_IsDisabled()
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Remote("origin", "main")];
        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Branches.SelectedBranch = workspace.Branches.Branches[1];

        workspace.Branches.RenameCommand.CanExecute(null).Should().BeFalse();
    }

    // The branch that blocks the name is made after the repository was read, as in a terminal beside Branchy.
    [Theory]
    [InlineData("topic", "topic", "already exists")]
    [InlineData("feature/x", "feature", "'refs/heads/feature/x' exists")]
    public Task CreateBranch_WithANameGitRefuses_ShowsGitsMessageInTheWindow(string madeInTerminal, string typedName, string gitsMessage) => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        repository.CommitFile("file.txt", "content");
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), repository.Path);
        repository.RunGit(["branch", madeInTerminal]);
        _context.BranchNameAnswers.Enqueue(new BranchNameAnswer(typedName, SwitchToBranch: true));

        await workspace.Branches.NewBranchCommand.ExecuteAsync(null);

        _context.BranchNameRefusals.Should().ContainSingle().Which.Should().Contain(gitsMessage);
    });

    [Fact]
    public async Task DeleteCommand_OnTheCurrentBranch_IsDisabled()
    {
        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.IsCurrent);

        workspace.Branches.DeleteCommand.CanExecute(null).Should().BeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task DeleteBranch_NotFullyMerged_AsksBeforeForcing(bool forces) => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        repository.CommitFile("file.txt", "content");
        repository.RunGit(["switch", "-c", "topic"]);
        repository.CommitFile("topic.txt", "content");
        repository.RunGit(["switch", "main"]);
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), repository.Path);
        _context.Answer = confirmation => confirmation.Action == "Delete" || forces;
        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.Name == "topic");

        await workspace.Branches.DeleteCommand.ExecuteAsync(null);

        _context.Confirmations.Select(confirmation => confirmation.Action).Should().Equal("Delete", "Delete anyway");
        workspace.Branches.Branches.Any(row => row.Branch.Name == "topic").Should().Be(!forces);
        _context.ErrorBanner.HasMessage.Should().BeFalse();
    });

    // The failure is not the unmerged one and therefore asks no second question.
    [Fact]
    public Task DeleteBranch_CheckedOutInALinkedWorktree_ShowsTheWorktreePath() => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        repository.CommitFile("file.txt", "content");
        var linked = repository.AddLinkedWorktree();
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), repository.Path);
        _context.Answer = _ => true;
        workspace.Branches.SelectedBranch = workspace.Branches.Branches.Single(row => row.Branch.Name == Path.GetFileName(linked));

        await workspace.Branches.DeleteCommand.ExecuteAsync(null);

        _context.Confirmations.Should().ContainSingle();
        _context.ErrorBanner.Message.Should().Contain("used by worktree at").And.Contain(Path.GetFileName(linked));
    });

    // A local branch named "origin/feature" has the same short name as the remote branch until git adds "heads/" to it.
    [Theory]
    [InlineData("refs/heads/feature")]
    [InlineData("refs/remotes/origin/feature")]
    [InlineData("refs/heads/origin/feature")]
    public Task Delete_OnRowBesideBranchesOfTheSameName_DeletesOnlyThatBranch(string deletedFullName) => UiThread.Run(async () =>
    {
        using var remote = new TempGitRepository(isBare: true);
        using var repository = new TempGitRepository();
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
