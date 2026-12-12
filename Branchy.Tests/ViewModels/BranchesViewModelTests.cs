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
        var shownBefore = branches.LocalBranches.ToList();
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: false, IsRemote: false), new Branch("feature", "feature", IsCurrent: true, IsRemote: false)];

        await branches.SwitchCommand.ExecuteAsync(branches.LocalBranches[1]);

        branches.LocalBranches.Should().Equal(shownBefore);
        branches.LocalBranches.Select(branch => branch.IsCurrent).Should().Equal(false, true);
    }

    [Fact]
    public async Task SwitchCommand_WithARemoteBranch_SwitchesToItsLocalName()
    {
        _context.Git.Branches = [new Branch("main", "main", IsCurrent: true, IsRemote: false), new Branch("upstream/feature", "feature", IsCurrent: false, IsRemote: true)];
        using var workspace = await _context.OpenWorkspaceAsync();

        await workspace.Branches.SwitchCommand.ExecuteAsync(workspace.Branches.RemoteBranches[0]);

        _context.Git.Commands.Should().Equal("switch feature");
    }
}
