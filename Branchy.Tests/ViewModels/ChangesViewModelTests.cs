using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using CommunityToolkit.Mvvm.Input;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class ChangesViewModelTests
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

        _context.Answer = _ => true;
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
        _context.Answer = _ => confirmed;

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
        _context.Answer = _ => true;
        SetChanges(files[0]);

        await changes.DiscardCommand.ExecuteAsync(null);

        changes.SelectedUnstagedChange!.Path.Should().Be("a.txt");
    }

    // The merge stops on file.txt and leaves the change to other.txt unstaged.
    [Fact]
    public Task Changes_WithConflicts_ListsThemInTheirOwnSection() => UiThread.Run(async () =>
    {
        using var temp = new TempGitRepository();
        temp.CommitConflictingBranches();
        temp.CommitFile("other.txt", "committed");
        temp.StopOnConflict(temp.Path, "merge", "other");
        temp.WriteFile("other.txt", "changed");
        using var repository = await Repository.OpenAsync(new GitCliService(), temp.Path);

        using var changes = new ChangesViewModel(repository, _ => Task.FromResult(false), _ => Task.CompletedTask, _context.ErrorBanner);

        changes.ConflictedChanges.Select(change => change.Path).Should().Equal("file.txt");
        changes.UnstagedChanges.Select(change => change.Path).Should().Equal("other.txt");
        changes.SelectedConflictedChange.Should().BeSameAs(changes.ConflictedChanges[0]);
        changes.StageAllCommand.CanExecute(null).Should().BeFalse();
    });

    // The cases are the markers git wrote, a file the user resolved and a binary file with a marker line.
    // The answer to the question is no.
    [Theory]
    [InlineData("<<<<<<< HEAD\nmain\n=======\nother\n>>>>>>> other\n", true)]
    [InlineData("resolved\n", false)]
    [InlineData("<<<<<<< HEAD\n\0", false)]
    public Task MarkResolved_WithMarkersLeft_AsksFirst(string content, bool asks) => UiThread.Run(async () =>
    {
        using var temp = new TempGitRepository();
        temp.CommitConflictingBranches();
        temp.StopOnConflict(temp.Path, "merge", "other");
        temp.WriteFile("file.txt", content);
        using var repository = await Repository.OpenAsync(new GitCliService(), temp.Path);
        var questions = new List<Confirmation>();
        using var changes = new ChangesViewModel(
            repository,
            confirmation =>
            {
                questions.Add(confirmation);
                return Task.FromResult(false);
            },
            _ => Task.CompletedTask,
            _context.ErrorBanner);

        await changes.MarkResolvedCommand.ExecuteAsync(null);

        questions.Should().HaveCount(asks ? 1 : 0);
        changes.ConflictedChanges.Should().HaveCount(asks ? 1 : 0);
    });

    // Two different renames of file.txt make it deleted by both sides.
    // The working tree then has no file.txt to look for markers in.
    [Fact]
    public Task MarkResolved_ForAFileBothSidesDeleted_ResolvesItWithoutAsking() => UiThread.Run(async () =>
    {
        using var temp = new TempGitRepository();
        temp.CommitFile("file.txt", "base");
        temp.RunGit(["switch", "--quiet", "-c", "other"]);
        temp.RunGit(["mv", "file.txt", "theirs.txt"]);
        temp.RunGit(["commit", "--quiet", "-m", "Renaming on other"]);
        temp.RunGit(["switch", "--quiet", "main"]);
        temp.RunGit(["mv", "file.txt", "ours.txt"]);
        temp.RunGit(["commit", "--quiet", "-m", "Renaming on main"]);
        temp.StopOnConflict(temp.Path, "merge", "other");
        using var repository = await Repository.OpenAsync(new GitCliService(), temp.Path);
        using var changes = new ChangesViewModel(repository, _ => Task.FromResult(false), _ => Task.CompletedTask, _context.ErrorBanner);
        changes.SelectedConflictedChange = changes.ConflictedChanges.Single(change => change.Change.Conflict == ConflictKind.BothDeleted);

        await changes.MarkResolvedCommand.ExecuteAsync(null);

        _context.ErrorBanner.Message.Should().BeNull();
        changes.ConflictedChanges.Select(change => change.Path).Should().Equal("ours.txt", "theirs.txt");
    });

    [Theory]
    [InlineData(null, ConflictKind.BothModified, false)]
    [InlineData("meld", ConflictKind.BothModified, true)]
    [InlineData("meld", ConflictKind.DeletedByThem, false)]
    public async Task OpenInMergeToolCommand_ForConflict_IsEnabledOnlyWithAToolAndBothSides(string? mergeTool, ConflictKind conflict, bool isEnabled)
    {
        _context.Git.MergeTool = mergeTool;
        SetChanges(new FileChange("a.txt", FileChangeKind.Conflicted, IsStaged: false, Conflict: conflict));

        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Changes.OpenInMergeToolCommand.CanExecute(null).Should().Be(isEnabled);
    }

    [Theory]
    [InlineData(OperationInProgress.Merge, "main", "feature")]
    [InlineData(OperationInProgress.Rebase, "the branch being rebased onto", "the commit being replayed")]
    [InlineData(OperationInProgress.CherryPick, "main", "the picked commit")]
    [InlineData(OperationInProgress.Revert, "main", "the reverted commit")]
    [InlineData(OperationInProgress.None, "main", "the stash")]
    public async Task TakeSideTooltip_ForOperation_NamesTheSide(OperationInProgress operation, string ours, string theirs)
    {
        var mergeSourceName = operation == OperationInProgress.Merge ? "feature" : null;
        _context.Git.Head = new RepositoryHead("main", "1a2b3c4d", operation, mergeSourceName);

        using var workspace = await _context.OpenWorkspaceAsync();

        workspace.Changes.TakeOursToolTip.Should().Be($"Keep the version of {ours}");
        workspace.Changes.TakeTheirsToolTip.Should().Be($"Keep the version of {theirs}");
    }

    private void SetChanges(params FileChange[] changes) =>
        _context.Git.Status = _context.Git.Status with { Changes = changes };
}
