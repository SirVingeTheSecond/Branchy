using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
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
/// Drives the real window with the keyboard on a real repository with a merge, a tag and a dirty tree.
/// </summary>
public class HistoryTests : IDisposable
{
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    // Row 0 is the working tree and row 1 the merge HEAD is on.
    // The merge brought other.txt against its first parent.
    // A refresh while the commit is shown keeps its diff.
    // The commit of the staged change removes row 0 and selects the new commit.
    // The refresh is the last read and cancels the loads of the commit.
    // No git process runs when the folder is deleted.
    [Fact]
    public Task History_WithKeyboardOnly_ShowsACommitAndItsDiff() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                _repository.RunGit(["config", "core.autocrlf", "false"]);
                _repository.CommitFile("main.txt", "main\n");
                _repository.RunGit(["switch", "-c", "other"]);
                _repository.CommitFile("other.txt", "other\n");
                _repository.RunGit(["switch", "main"]);
                _repository.CommitFile("base.txt", "base\n");
                _repository.RunGit(["merge", "--no-ff", "-m", "Merging other", "other"]);
                _repository.RunGit(["tag", "v1"]);
                _repository.WriteFile("main.txt", "changed\n");
                var errorBanner = new ErrorBannerViewModel(new FakeLogService());
                var viewModel = new MainWindowViewModel(
                    new GitCliService(),
                    new FakeFileDialogService(),
                    new FakeFileWatcherService(),
                    new FakeSettingsService(),
                    new Dialogs(
                        _ => Task.FromResult(false),
                        (_, _) => Task.CompletedTask,
                        _ => Task.CompletedTask,
                        () => Task.FromResult<StashRequest?>(null)),
                    TimeProvider.System,
                    errorBanner);
                var window = new MainWindow { Settings = new FakeSettingsService(), DataContext = viewModel };
                window.Show();
                var open = viewModel.OpenRecentCommand.ExecuteAsync(_repository.Path);
                WindowInput.WaitUntil(() => open.IsCompleted && viewModel.Workspace?.History.Rows.Count == 5);
                var workspace = viewModel.Workspace!;
                var history = workspace.History;

                history.SelectedRow.Should().BeSameAs(history.Rows[0]);
                history.Rows[0].Commit.IsWorkingTree.Should().BeTrue();
                history.Rows[1].Graph.Edges().Count(edge => edge.Kind == GraphEdgeKind.Outgoing).Should().Be(2);
                WindowInput.FocusRow(window, "HistoryList", 0);
                WindowInput.Press(window, new KeyGesture(Key.Down));
                WindowInput.WaitUntil(() => workspace.Diff.Lines.Any(line => line.Text == "+other"));
                workspace.CommitFiles.Files.Select(file => file.Path).Should().Equal("other.txt");
                workspace.Diff.Selection.SelectAll();
                workspace.Diff.StageLinesCommand.CanExecute(null).Should().BeFalse();
                WindowInput.Press(window, new KeyGesture(Key.Tab));
                FocusedList(window).Should().Be("CommitFileList");
                WindowInput.Press(window, Shortcuts.Refresh);
                WindowInput.WaitUntil(() => !workspace.RefreshCommand.IsRunning);
                workspace.Diff.Lines.Should().Contain(line => line.Text == "+other");

                WindowInput.FocusRow(window, "HistoryList", 1);
                WindowInput.Press(window, new KeyGesture(Key.Up));
                WindowInput.WaitUntil(() => workspace.IsWorkingTreeShown);
                WindowInput.FocusRow(window, "UnstagedList", 0);
                WindowInput.Press(window, new KeyGesture(Key.Space));
                WindowInput.WaitUntil(() => workspace.Changes.StagedChanges.Count == 1);
                workspace.Commit.Message = "Changing main";
                WindowInput.Press(window, Shortcuts.Commit);
                WindowInput.WaitUntil(() => history.Rows[0].Commit.Subject == "Changing main");

                history.Rows.Should().NotContain(row => row.Commit.IsWorkingTree);
                WindowInput.WaitUntil(() => workspace.CommitFiles.SelectedFile?.Path == "main.txt" && workspace.Diff.HasFile);

                // The tree turns dirty again and its row takes the selection back from HEAD.
                _repository.WriteFile("main.txt", "changed again\n");
                WindowInput.Press(window, Shortcuts.Refresh);
                WindowInput.WaitUntil(() => !workspace.RefreshCommand.IsRunning);
                history.SelectedRow.Should().BeSameAs(history.Rows[0]);
                history.Rows[0].Commit.IsWorkingTree.Should().BeTrue();
                errorBanner.Message.Should().BeNull();
                window.Close();
            },
            CancellationToken.None);

    // The fake git service opens any folder that exists and lists a linear history.
    // The reload brings more new commits on top than the list shows at once.
    // The selected commit then moves below the rows that were on screen.
    [Fact]
    public Task History_AfterReload_ShowsTheSelectedCommit() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                const int SelectedIndex = 1_500;
                const int NewCommitCount = 200;
                var context = new ViewModels.ViewModelTestContext();
                IReadOnlyList<Commit> commits = [.. Enumerable.Range(0, 2_000).Select(id => CommitOf($"{id}"))];
                context.Git.Commits = commits;
                context.Git.Head = context.Git.Head with { CommitId = "0" };
                var viewModel = context.CreateMainWindow();
                var window = new MainWindow { Settings = context.Settings, DataContext = viewModel };
                window.Show();
                viewModel.OpenRecentCommand.Execute(AppContext.BaseDirectory);
                WindowInput.WaitUntil(() => viewModel.Workspace?.History.Rows.Count == commits.Count);
                var history = viewModel.Workspace!.History;
                var list = WindowInput.Find<TableView>(window, "HistoryList");
                list.ScrollIntoView(SelectedIndex);
                history.SelectedRow = history.Rows[SelectedIndex];
                Dispatcher.UIThread.RunJobs();

                context.Git.Commits = [.. Enumerable.Range(0, NewCommitCount).Select(id => CommitOf($"new {id}")), .. commits];
                context.Git.Head = context.Git.Head with { CommitId = "new 0" };
                viewModel.Workspace.RefreshCommand.Execute(null);
                WindowInput.WaitUntil(() => history.Rows.Count == commits.Count + NewCommitCount);
                Dispatcher.UIThread.RunJobs();

                var top = list.ContainerFromIndex(SelectedIndex + NewCommitCount)?.TranslatePoint(default, list)?.Y;
                top.Should().BeInRange(0, list.Bounds.Height);
                window.Close();
            },
            CancellationToken.None);

    private static Commit CommitOf(string id) => new(id, id, [], "Author", DateTimeOffset.UnixEpoch, "Subject", []);

    private static string? FocusedList(Window window) =>
        (window.FocusManager?.GetFocusedElement() as Visual)?.FindAncestorOfType<TableView>(includeSelf: true)?.Name;
}
