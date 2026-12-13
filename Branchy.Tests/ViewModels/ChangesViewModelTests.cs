using Branchy.Models;
using Branchy.ViewModels;
using CommunityToolkit.Mvvm.Input;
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

    public static TheoryData<Func<ChangesViewModel, IAsyncRelayCommand>, bool> CommandsThatMoveTheFileOutOfItsList => new()
    {
        { changes => changes.StageCommand, false },
        { changes => changes.UnstageCommand, true },
        { changes => changes.DiscardCommand, false },
    };

    // The file a.txt has staged and unstaged changes.
    // Each command leaves it only in the other list.
    [Theory]
    [MemberData(nameof(CommandsThatMoveTheFileOutOfItsList))]
    public async Task Command_WithTheFirstFileOfAListSelected_SelectsTheNextFileInTheSameList(Func<ChangesViewModel, IAsyncRelayCommand> command, bool isStaged)
    {
        var bothChanged = new[] { new FileChange("a.txt", FileChangeKind.Modified, IsStaged: true), new FileChange("a.txt", FileChangeKind.Modified, IsStaged: false) };
        var next = new FileChange("b.txt", FileChangeKind.Modified, isStaged);
        SetChanges([.. bothChanged, next]);
        using var workspace = await _context.OpenWorkspaceAsync();
        var changes = workspace.Changes;
        if (isStaged)
        {
            changes.SelectedStagedChange = changes.StagedChanges[0];
        }
        else
        {
            changes.SelectedUnstagedChange = changes.UnstagedChanges[0];
        }

        _context.ConfirmsDiscard = true;
        SetChanges(bothChanged.Single(change => change.IsStaged != isStaged), next);

        await command(changes).ExecuteAsync(null);

        changes.SelectedChange!.Path.Should().Be("b.txt");
        changes.SelectedChange.Change.IsStaged.Should().Be(isStaged);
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

    [Fact]
    public async Task DiscardCommand_WithTheLastFileSelected_SelectsTheFileAboveIt()
    {
        FileChange[] files = [new("a.txt", FileChangeKind.Modified, IsStaged: false), new("b.txt", FileChangeKind.Modified, IsStaged: false)];
        SetChanges(files);
        using var workspace = await _context.OpenWorkspaceAsync();
        var changes = workspace.Changes;
        changes.SelectedUnstagedChange = changes.UnstagedChanges[1];
        _context.ConfirmsDiscard = true;
        SetChanges(files[0]);

        await changes.DiscardCommand.ExecuteAsync(null);

        changes.SelectedUnstagedChange!.Path.Should().Be("a.txt");
    }

    private void SetChanges(params FileChange[] changes) =>
        _context.Git.Status = _context.Git.Status with { Changes = changes };
}
