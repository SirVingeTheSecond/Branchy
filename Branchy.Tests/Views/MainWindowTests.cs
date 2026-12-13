using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Branchy.Models;
using Branchy.Tests.ViewModels;
using Branchy.ViewModels;
using Branchy.Views;
using CommunityToolkit.Mvvm.Input;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Views;

public sealed class MainWindowTests
{
    private readonly ViewModelTestContext _context = new();

    // The commit message box has focus and text so that the keys pass through it as they do while the user types.
    // No menu is opened because a gesture must work before its menu has ever been shown.
    // The action is synchronous because an async one makes Dispatch return a Task<Task> whose inner failures xUnit never sees.
    [Theory]
    [InlineData(nameof(Shortcuts.OpenRepository))]
    [InlineData(nameof(Shortcuts.Refresh))]
    [InlineData(nameof(Shortcuts.Pull))]
    [InlineData(nameof(Shortcuts.Push))]
    [InlineData(nameof(Shortcuts.Fetch))]
    [InlineData(nameof(Shortcuts.Commit))]
    [InlineData(nameof(Shortcuts.NewBranch))]
    public Task Shortcut_PressedInTheCommitMessageBox_RunsItsCommandAndItsMenuItemShowsIt(string shortcut) =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                var viewModel = _context.CreateMainWindow();
                // The fake git service opens any folder that exists.
                viewModel.OpenRecentCommand.Execute(AppContext.BaseDirectory);
                Dispatcher.UIThread.RunJobs();
                var workspace = viewModel.Workspace ?? throw new InvalidOperationException(_context.ErrorBanner.Message);
                workspace.Commit.Message = "Message";
                var window = new MainWindow { Settings = _context.Settings, DataContext = viewModel };
                window.Show();
                var messageBox = window.GetVisualDescendants().OfType<TextBox>().Single();
                messageBox.Focus();
                messageBox.IsFocused.Should().BeTrue();
                var (gesture, command) = GetShortcut(shortcut, viewModel, workspace);

                WindowInput.Press(window, gesture);

                command.ExecutionTask.Should().NotBeNull();
                window.GetLogicalDescendants().OfType<MenuItem>().Single(item => item.Command == command).InputGesture.Should().Be(gesture);
                window.Close();
            },
            CancellationToken.None);

    [Theory]
    [InlineData("UnstagedList", "Space", "stage unstaged.txt")]
    [InlineData("UnstagedList", "Enter", "stage unstaged.txt")]
    [InlineData("UnstagedList", "Shift+Delete", "restore unstaged.txt")]
    [InlineData("StagedList", "Space", "unstage staged.txt")]
    [InlineData("StagedList", "Enter", "unstage staged.txt")]
    [InlineData("ConflictList", "Space", "stage conflicted.txt")]
    [InlineData("ConflictList", "Enter", "open conflicted.txt")]
    public Task FileList_Key_RunsItsCommandOnTheSelectedFile(string listName, string key, string expectedCommand) =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                var window = ShowWindowWithChanges();
                WindowInput.FocusRow(window, listName, 0);

                WindowInput.Press(window, KeyGesture.Parse(key));

                var openedFiles = _context.OpenedFiles.Select(path => $"open {Path.GetFileName(path)}");
                _context.Git.Commands.Concat(openedFiles).Should().Equal(expectedCommand);
                window.Close();
            },
            CancellationToken.None);

    [Fact]
    public Task BranchList_Enter_SwitchesToTheSelectedBranch() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                _context.Git.Branches = [TestBranch.Local("main", isCurrent: true), TestBranch.Local("feature")];
                var window = ShowWindowWithChanges();
                WindowInput.FocusRow(window, "BranchList", 1);

                WindowInput.Press(window, new KeyGesture(Key.Enter));

                _context.Git.Commands.Should().Equal("switch feature");
                window.Close();
            },
            CancellationToken.None);

    // The fake git status does not change and the refresh after the stage replaces the rows with equal ones.
    [Fact]
    public Task FileList_RefreshThatReplacesTheFocusedRow_KeepsTheKeysWorking() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                var window = ShowWindowWithChanges();
                WindowInput.FocusRow(window, "UnstagedList", 0);
                WindowInput.Press(window, new KeyGesture(Key.Space));

                WindowInput.Press(window, new KeyGesture(Key.Space));

                _context.Git.Commands.Should().Equal("stage unstaged.txt", "stage unstaged.txt");
                window.Close();
            },
            CancellationToken.None);

    private MainWindow ShowWindowWithChanges()
    {
        _context.Answer = _ => true;
        _context.Git.Status = new RepositoryStatus(
            new UpstreamCounts(0, 0),
            [
                new FileChange("staged.txt", FileChangeKind.Modified, IsStaged: true),
                new FileChange("unstaged.txt", FileChangeKind.Modified, IsStaged: false),
                new FileChange("conflicted.txt", FileChangeKind.Conflicted, IsStaged: false, Conflict: ConflictKind.BothModified)
            ]);
        var viewModel = _context.CreateMainWindow();
        viewModel.OpenRecentCommand.Execute(AppContext.BaseDirectory);
        Dispatcher.UIThread.RunJobs();
        var window = new MainWindow { Settings = _context.Settings, DataContext = viewModel };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static (KeyGesture Gesture, IAsyncRelayCommand Command) GetShortcut(
        string shortcut,
        MainWindowViewModel viewModel,
        WorkspaceViewModel workspace) => shortcut switch
        {
            nameof(Shortcuts.OpenRepository) => (Shortcuts.OpenRepository, viewModel.OpenCommand),
            nameof(Shortcuts.Refresh) => (Shortcuts.Refresh, workspace.RefreshCommand),
            nameof(Shortcuts.Pull) => (Shortcuts.Pull, workspace.PullCommand),
            nameof(Shortcuts.Push) => (Shortcuts.Push, workspace.PushCommand),
            nameof(Shortcuts.Fetch) => (Shortcuts.Fetch, workspace.FetchCommand),
            nameof(Shortcuts.Commit) => (Shortcuts.Commit, workspace.Commit.CommitCommand),
            nameof(Shortcuts.NewBranch) => (Shortcuts.NewBranch, workspace.Branches.NewBranchCommand),
            _ => throw new ArgumentOutOfRangeException(nameof(shortcut), shortcut, "Shortcuts has no gesture of this name."),
        };
}
