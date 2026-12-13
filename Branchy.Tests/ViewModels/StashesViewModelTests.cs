using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class StashesViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new() { Answer = _ => true };
    private readonly TemporaryGitRepository _gitRepository = new();

    public StashesViewModelTests()
    {
        _gitRepository.RunGit(["config", "core.autocrlf", "false"]);
        _gitRepository.CommitFile("file.txt", "base");
    }

    public void Dispose() => _gitRepository.Dispose();

    // A stash made in a terminal moves the selected stash from stash@{0} to stash@{1}.
    [Fact]
    public Task DropCommand_AfterAStashMadeInATerminal_RefusesAndReadsTheList() => UIThread.Run(async () =>
    {
        Stash("selected");
        using var workspace = await _context.OpenWorkspaceAsync(new GitCliService(), _gitRepository.Path);
        var stashes = workspace.Stashes;
        stashes.SelectedStash = stashes.Stashes[0];
        Stash("terminal");

        await stashes.DropCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().Be("The stash list changed. Select the stash again.");
        stashes.Stashes.Select(stash => stash.Stash.Message).Should().Equal("On main: terminal", "On main: selected");
    });

    private void Stash(string message)
    {
        _gitRepository.WriteFile("file.txt", message);
        _gitRepository.RunGit(["stash", "push", "-m", message]);
    }
}
