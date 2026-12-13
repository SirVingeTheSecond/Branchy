using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Branchy.Tests.ViewModels;
using Branchy.ViewModels;
using Branchy.Views;
using CommunityToolkit.Mvvm.Input;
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
    [InlineData(nameof(Shortcuts.Commit))]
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

                window.KeyPress(gesture.Key, (RawInputModifiers)gesture.KeyModifiers, PhysicalKey.None, null);
                window.KeyRelease(gesture.Key, (RawInputModifiers)gesture.KeyModifiers, PhysicalKey.None, null);
                Dispatcher.UIThread.RunJobs();

                command.ExecutionTask.Should().NotBeNull();
                window.GetLogicalDescendants().OfType<MenuItem>().Single(item => item.Command == command).InputGesture.Should().Be(gesture);
                window.Close();
            },
            CancellationToken.None);

    private static (KeyGesture Gesture, IAsyncRelayCommand Command) GetShortcut(
        string shortcut,
        MainWindowViewModel viewModel,
        WorkspaceViewModel workspace) => shortcut switch
        {
            nameof(Shortcuts.OpenRepository) => (Shortcuts.OpenRepository, viewModel.OpenCommand),
            nameof(Shortcuts.Refresh) => (Shortcuts.Refresh, workspace.RefreshCommand),
            nameof(Shortcuts.Pull) => (Shortcuts.Pull, workspace.PullCommand),
            nameof(Shortcuts.Push) => (Shortcuts.Push, workspace.PushCommand),
            nameof(Shortcuts.Commit) => (Shortcuts.Commit, workspace.Commit.CommitCommand),
            _ => throw new ArgumentOutOfRangeException(nameof(shortcut), shortcut, "Shortcuts has no gesture of this name."),
        };
}
