using Branchy.Services;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class BranchesViewModelTests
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
        branches.Branches.Select(branch => branch.IsCurrent).Should().Equal(false, true);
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

    [Fact]
    public async Task Refresh_WithANewBranch_KeepsTheSelectedBranch()
    {
        _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Local("feature")];
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Branches.SelectedBranch = workspace.Branches.Branches[1];
        _context.Git.Branches = [.. _context.Git.Branches, TestBranch.Local("fix")];

        await workspace.RefreshCommand.ExecuteAsync(null);

        workspace.Branches.SelectedBranch.Should().BeSameAs(workspace.Branches.Branches.Single(branch => branch.Name == "feature"));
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
    public async Task CreateBranch_WithANameGitRefuses_ShowsGitsMessageInTheWindow(string madeInTerminal, string typedName, string gitsMessage)
    {
        using var repository = new TempGitRepository();
        repository.CommitFile("file.txt", "content");
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), repository.Path);
        repository.RunGit(["branch", madeInTerminal]);
        _context.BranchNameAnswers.Enqueue(new BranchNameAnswer(typedName, SwitchToBranch: true));

        await workspace.Branches.NewBranchCommand.ExecuteAsync(null);

        _context.BranchNameRefusals.Should().ContainSingle().Which.Should().Contain(gitsMessage);
    }
}
