using Branchy.Models;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class ChangesViewModelTests
{
    private static readonly FileChange StagedFile = new("staged.txt", FileChangeKind.Modified, IsStaged: true);
    private static readonly FileChange UnstagedFile = new("unstaged.txt", FileChangeKind.Modified, IsStaged: false);

    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task SelectedStagedChange_WhileAnUnstagedFileIsSelected_ClearsTheUnstagedSelection()
    {
        SetChanges(StagedFile, UnstagedFile);
        using var workspace = await _context.OpenWorkspaceAsync();
        var changes = workspace.Changes;
        changes.SelectedUnstagedChange = changes.UnstagedChanges[0];

        changes.SelectedStagedChange = changes.StagedChanges[0];

        changes.SelectedUnstagedChange.Should().BeNull();
        changes.SelectedChange.Should().BeSameAs(changes.StagedChanges[0]);
    }

    [Fact]
    public async Task StageCommand_WithTheSelectedFile_SelectsItInTheStagedSection()
    {
        SetChanges(UnstagedFile);
        using var workspace = await _context.OpenWorkspaceAsync();
        var changes = workspace.Changes;
        changes.SelectedUnstagedChange = changes.UnstagedChanges[0];
        SetChanges(UnstagedFile with { IsStaged = true });

        await changes.StageCommand.ExecuteAsync(null);

        changes.SelectedStagedChange!.Path.Should().Be("unstaged.txt");
    }

    [Theory]
    [InlineData(true, new[] { "restore unstaged.txt" })]
    [InlineData(false, new string[0])]
    public async Task DiscardCommand_WithTheAnswerToTheQuestion_DiscardsOnlyWhenConfirmed(bool confirmed, string[] expectedCommands)
    {
        SetChanges(UnstagedFile);
        using var workspace = await _context.OpenWorkspaceAsync();
        var changes = workspace.Changes;
        changes.SelectedUnstagedChange = changes.UnstagedChanges[0];
        _context.ConfirmsDiscard = confirmed;

        await changes.DiscardCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal(expectedCommands);
    }

    private void SetChanges(params FileChange[] changes) =>
        _context.Git.Status = _context.Git.Status with { Changes = changes };
}
