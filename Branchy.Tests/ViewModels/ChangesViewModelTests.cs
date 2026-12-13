using Branchy.Models;
using Branchy.ViewModels;
using CommunityToolkit.Mvvm.Input;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class ChangesViewModelTests
{
    private static readonly FileChange StagedA = new("a.txt", FileChangeKind.Modified, IsStaged: true);
    private static readonly FileChange UnstagedA = new("a.txt", FileChangeKind.Modified, IsStaged: false);
    private static readonly FileChange StagedB = new("b.txt", FileChangeKind.Modified, IsStaged: true);
    private static readonly FileChange UnstagedB = new("b.txt", FileChangeKind.Modified, IsStaged: false);

    private readonly ViewModelTestContext _context = new();

    public static TheoryData<Func<ChangesViewModel, IAsyncRelayCommand>, FileChange[], Action<ChangesViewModel>, FileChange[], FileChange> CommandsAndTheNeighborTheySelect => new()
    {
        { changes => changes.StageCommand, [StagedA, UnstagedA, UnstagedB], changes => changes.SelectedUnstagedChange = changes.UnstagedChanges[0], [StagedA, UnstagedB], UnstagedB },
        { changes => changes.UnstageCommand, [StagedA, UnstagedA, StagedB], changes => changes.SelectedStagedChange = changes.StagedChanges[0], [UnstagedA, StagedB], StagedB },
        { changes => changes.DiscardCommand, [StagedA, UnstagedA, UnstagedB], changes => changes.SelectedUnstagedChange = changes.UnstagedChanges[0], [StagedA, UnstagedB], UnstagedB },
        { changes => changes.DiscardCommand, [UnstagedA, UnstagedB], changes => changes.SelectedUnstagedChange = changes.UnstagedChanges[1], [UnstagedA], UnstagedA },
    };

    [Theory]
    [MemberData(nameof(CommandsAndTheNeighborTheySelect))]
    public async Task Command_WithASelectedFile_SelectsTheNeighborInTheSameList(
        Func<ChangesViewModel, IAsyncRelayCommand> command,
        FileChange[] before,
        Action<ChangesViewModel> select,
        FileChange[] after,
        FileChange expectedSelection)
    {
        SetChanges(before);
        using var workspace = await _context.OpenWorkspaceAsync();
        var changes = workspace.Changes;
        select(changes);
        _context.ConfirmsDiscard = true;
        SetChanges(after);

        await command(changes).ExecuteAsync(null);

        changes.SelectedChange!.Change.Should().Be(expectedSelection);
    }

    [Theory]
    [InlineData(true, new[] { "restore a.txt" })]
    [InlineData(false, new string[0])]
    public async Task DiscardCommand_WithTheAnswerToTheQuestion_DiscardsOnlyWhenConfirmed(bool confirmed, string[] expectedCommands)
    {
        SetChanges(UnstagedA);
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
