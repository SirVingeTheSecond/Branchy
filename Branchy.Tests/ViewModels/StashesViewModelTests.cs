using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class StashesViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new();
    private readonly TempGitRepository _repository = new();

    public StashesViewModelTests()
    {
        _repository.RunGit(["config", "core.autocrlf", "false"]);
        _repository.CommitFile("file.txt", "base");
    }

    public void Dispose() => _repository.Dispose();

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

    [Fact]
    public Task DropCommand_Confirmed_RemovesOnlyThatStash() => UiThread.Run(async () =>
    {
        Stash("first");
        Stash("second");
        Stash("third");
        using var workspace = await OpenWorkspaceAsync(confirms: true);
        var stashes = workspace.Stashes;
        stashes.SelectedStash = stashes.Stashes[1];

        await stashes.DropCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().BeNull();
        stashes.Stashes.Select(stash => stash.Entry.Message).Should().Equal("On main: third", "On main: first");
    });

    // A stash made in a terminal moves the selected stash from stash@{0} to stash@{1}.
    [Fact]
    public Task DropCommand_AfterAStashMadeInATerminal_RefusesAndReadsTheList() => UiThread.Run(async () =>
    {
        Stash("selected");
        using var workspace = await OpenWorkspaceAsync(confirms: true);
        var stashes = workspace.Stashes;
        stashes.SelectedStash = stashes.Stashes[0];
        Stash("terminal");

        await stashes.DropCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().Be("The stash list changed. Select the stash again.");
        stashes.Stashes.Select(stash => stash.Entry.Message).Should().Equal("On main: terminal", "On main: selected");
    });

    // Git keeps the stash each time it refuses or stops.
    [Theory]
    [InlineData("conflict", "The stash is kept")]
    [InlineData("local change", "Local changes would be overwritten")]
    [InlineData("untracked file", "in the way: new.txt")]
    public Task PopCommand_WithAnObstacle_KeepsTheStashAndSaysWhy(string obstacle, string expectedMessage) => UiThread.Run(async () =>
    {
        _repository.WriteFile("file.txt", "stashed");
        _repository.WriteFile("new.txt", "stashed");
        _repository.RunGit(["stash", "push", "--include-untracked"]);
        ArrangeObstacle(obstacle);
        using var workspace = await OpenWorkspaceAsync(confirms: false);
        var stashes = workspace.Stashes;
        stashes.SelectedStash = stashes.Stashes[0];

        await stashes.PopCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().Contain(expectedMessage);
        stashes.Stashes.Count.Should().Be(1);
    });

    private void ArrangeObstacle(string obstacle)
    {
        switch (obstacle)
        {
            case "conflict":
                _repository.CommitFile("file.txt", "committed");
                break;
            case "local change":
                _repository.WriteFile("file.txt", "local");
                break;
            case "untracked file":
                _repository.WriteFile("new.txt", "in the way");
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle, "Unknown obstacle.");
        }
    }

    private void Stash(string message)
    {
        _repository.WriteFile("file.txt", message);
        _repository.RunGit(["stash", "push", "-m", message]);
    }

    private async Task<WorkspaceViewModel> OpenWorkspaceAsync(bool confirms) =>
        new(
            await Repository.OpenAsync(new GitCliService(), _repository.Path),
            new FakeFileWatcherService(),
            _context.Dialogs with { Confirm = _ => Task.FromResult(confirms) },
            TimeProvider.System,
            _context.ErrorBanner);
}
