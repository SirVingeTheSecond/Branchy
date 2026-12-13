using Branchy.Models;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class StashesViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    // Git exits with 0 in a clean working tree and the user would see nothing happen.
    // The menu item and the button ask again only when the command raises CanExecuteChanged.
    [Fact]
    public async Task StashCommand_AfterTheCleanTreeGetsAChange_BecomesEnabled()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var stash = workspace.Stashes.StashCommand;
        var disabledWhileClean = !stash.CanExecute(null);
        var raised = false;
        stash.CanExecuteChanged += (_, _) => raised = stash.CanExecute(null);
        _context.Git.Status = _context.Git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false)] };

        await workspace.RefreshCommand.ExecuteAsync(null);

        disabledWhileClean.Should().BeTrue();
        raised.Should().BeTrue();
    }
}
