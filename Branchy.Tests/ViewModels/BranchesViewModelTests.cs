using Branchy.Models;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class BranchesViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task SwitchCommand_WithAnotherBranch_KeepsTheShownBranchesAndMovesTheCurrentMarker()
    {
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: true, IsRemote: false), new Branch("feature", "feature", IsCurrent: false, IsRemote: false)];
        using var workspace = await _context.OpenWorkspaceAsync();
        var branches = workspace.Branches;
        var shownBefore = branches.Branches.ToList();
        branches.SelectedBranch = branches.Branches[1];
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: false, IsRemote: false), new Branch("feature", "feature", IsCurrent: true, IsRemote: false)];

        await branches.SwitchCommand.ExecuteAsync(null);

        branches.Branches.Should().Equal(shownBefore);
        branches.Branches.Select(branch => branch.IsCurrent).Should().Equal(false, true);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SwitchCommand_WithTheCurrentBranchOrItsRemoteBranchSelected_CannotExecute(int selectedRow)
    {
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: true, IsRemote: false), new Branch("origin/main", "main", IsCurrent: false, IsRemote: true)];
        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Branches.SelectedBranch = workspace.Branches.Branches[selectedRow];

        workspace.Branches.SwitchCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task SwitchCommand_WithARemoteBranch_SwitchesToItsLocalName()
    {
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: true, IsRemote: false), new Branch("upstream/feature", "feature", IsCurrent: false, IsRemote: true)];
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Branches.SelectedBranch = workspace.Branches.Branches[1];

        await workspace.Branches.SwitchCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal("switch feature");
    }

    [Fact]
    public async Task Refresh_WithANewBranch_KeepsTheSelectedBranch()
    {
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: true, IsRemote: false), new Branch("feature", "feature", IsCurrent: false, IsRemote: false)];
        using var workspace = await _context.OpenWorkspaceAsync();
        workspace.Branches.SelectedBranch = workspace.Branches.Branches[1];
        _context.Git.Branches = [.. _context.Git.Branches, new Branch("fix", "fix", IsCurrent: false, IsRemote: false)];

        await workspace.RefreshCommand.ExecuteAsync(null);

        workspace.Branches.SelectedBranch.Should().BeSameAs(workspace.Branches.Branches.Single(branch => branch.Name == "feature"));
    }
}
