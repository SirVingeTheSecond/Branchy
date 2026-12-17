using Avalonia.Headless;
using Avalonia.Input;
using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using Branchy.Views;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Views;

/// <summary>
/// Drives the real window with the keyboard on a real repository with the real file watcher.
/// </summary>
public class StashWorkflowTests : IDisposable
{
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    // The stash is made in the stash window, applied from the context menu and popped with Enter.
    // A stash made with git in a terminal reaches the list through the watcher.
    // Shift+Delete asks first.
    // The first answer is no.
    // The last pop stops on a conflict and keeps its stash.
    [Fact]
    public Task Stash_WithKeyboardOnly_StashesAppliesPopsAndDrops() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                _repository.RunGit(["config", "core.autocrlf", "false"]);
                _repository.CommitFile("file.txt", "base");
                _repository.WriteFile("file.txt", "changed");
                _repository.WriteFile("new.txt", "new");
                var errorBanner = new ErrorBannerViewModel(new FakeLogService());
                var questions = new List<Confirmation>();
                var answers = new Queue<bool>([false, true]);
                using var watcher = new FileWatcherService();
                MainWindow? window = null;
                var viewModel = new MainWindowViewModel(
                    new GitCliService(),
                    new FakeFileDialogService(),
                    watcher,
                    new FakeSettingsService(),
                    new Dialogs(
                        confirmation =>
                        {
                            questions.Add(confirmation);
                            return Task.FromResult(answers.Dequeue());
                        },
                        (_, _) => Task.CompletedTask,
                        _ => Task.CompletedTask,
                        () => StashWindow.AskAsync(window!)),
                    TimeProvider.System,
                    errorBanner);
                window = new MainWindow { Settings = new FakeSettingsService(), DataContext = viewModel };
                window.Show();
                var open = viewModel.OpenRecentCommand.ExecuteAsync(_repository.Path);
                WindowInput.WaitUntil(() => open.IsCompleted);
                var workspace = viewModel.Workspace!;
                var stashes = workspace.Stashes;

                WindowInput.ChooseMenuItem(window, Key.C, Key.H);
                var stashWindow = window.OwnedWindows.OfType<StashWindow>().Single();
                stashWindow.KeyTextInput("half done");
                WindowInput.Press(stashWindow, new KeyGesture(Key.Enter));
                WindowInput.WaitUntil(() => stashes.Stashes.Count == 1 && workspace.Changes.IsClean);
                stashes.Stashes[0].Entry.Message.Should().Be("On main: half done");

                WindowInput.FocusRow(window, "StashList", 0);
                WindowInput.Press(window, new KeyGesture(Key.Apps));
                WindowInput.Press(window, new KeyGesture(Key.Down));
                WindowInput.Press(window, new KeyGesture(Key.Enter));
                // The watcher ignores changes while a command of Branchy runs.
                // The terminal therefore waits until the apply has finished.
                WindowInput.WaitUntil(() => !stashes.ApplyCommand.IsRunning);
                workspace.Changes.UnstagedChanges.Count.Should().Be(2);
                stashes.Stashes.Count.Should().Be(1);

                _repository.RunGit(["stash", "push", "--include-untracked", "-m", "terminal"]);
                WindowInput.WaitUntil(() => stashes.Stashes.Count == 2 && workspace.Changes.IsClean);

                WindowInput.FocusRow(window, "StashList", 1);
                WindowInput.Press(window, new KeyGesture(Key.Enter));
                WindowInput.WaitUntil(() => stashes.Stashes.Count == 1 && workspace.Changes.UnstagedChanges.Count == 2);
                stashes.Stashes[0].Entry.Message.Should().Be("On main: terminal");

                WindowInput.FocusRow(window, "StashList", 0);
                WindowInput.Press(window, new KeyGesture(Key.Delete, KeyModifiers.Shift));
                WindowInput.WaitUntil(() => !stashes.DropCommand.IsRunning);
                WindowInput.Press(window, new KeyGesture(Key.Delete, KeyModifiers.Shift));
                WindowInput.WaitUntil(() => !stashes.DropCommand.IsRunning);
                stashes.Stashes.Count.Should().Be(0);
                questions.Should().Equal(
                    new Confirmation("Drop the stash \"On main: terminal\"? Branchy cannot restore it.", "Drop"),
                    new Confirmation("Drop the stash \"On main: terminal\"? Branchy cannot restore it.", "Drop"));

                _repository.RunGit(["stash", "push", "-m", "conflicting"]);
                _repository.CommitFile("file.txt", "committed");
                WindowInput.WaitUntil(() => stashes.Stashes.Count == 1 && workspace.Changes.UnstagedChanges.Count == 1);
                WindowInput.FocusRow(window, "StashList", 0);
                WindowInput.Press(window, new KeyGesture(Key.Enter));
                WindowInput.WaitUntil(() => errorBanner.HasMessage);

                errorBanner.Message.Should().Contain("The stash is kept");
                stashes.Stashes.Count.Should().Be(1);
                workspace.Changes.ConflictedChanges.Should().ContainSingle(change => change.Path == "file.txt");
                window.Close();
            },
            CancellationToken.None);
}
