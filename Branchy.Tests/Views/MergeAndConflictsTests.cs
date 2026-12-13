using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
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
/// Drives the real window with the keyboard on a real repository where main and feature change the same files differently.
/// </summary>
public sealed class MergeAndConflictsTests : IDisposable
{
    private static readonly TimeSpan GitWait = TimeSpan.FromSeconds(20);

    private readonly TempGitRepository _repository = new();
    private readonly List<Confirmation> _confirmations = [];
    private readonly ErrorBannerViewModel _errorBanner = new(new FakeLogService());

    public void Dispose() => _repository.Dispose();

    // The branch list shows feature above main and the arrow key moves from main to feature.
    // Take ours keeps a.txt of main and Take theirs keeps b.txt of feature.
    [Fact]
    public Task MergeAndConflicts_WithKeyboardOnly_MergesResolvesAndCommits() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                CommitDivergingBranches();
                var (window, workspace) = ShowWindow();
                WindowInput.FocusRow(window, "BranchList", 1);
                WindowInput.Press(window, new KeyGesture(Key.Up));

                WindowInput.ChooseMenuItem(window, Key.R, Key.M);
                WaitUntil(() => workspace.Changes.ConflictedCount == 2 && workspace.Commit.Message.Length > 0);
                var bannerWithConflicts = workspace.OperationBanner.Text;
                WindowInput.FocusRow(window, "ConflictList", 0);
                WindowInput.ChooseMenuItem(window, Key.C, Key.O);
                WaitUntil(() => workspace.Changes.ConflictedCount == 1);
                WindowInput.ChooseMenuItem(window, Key.C, Key.T);
                WaitUntil(() => workspace.Changes.ConflictedCount == 0);
                var bannerWithoutConflicts = workspace.OperationBanner.Text;
                var canContinue = workspace.OperationBanner.ContinueCommand.CanExecute(null);
                WindowInput.ChooseMenuItem(window, Key.R, Key.O);
                WaitUntil(() => !workspace.OperationBanner.IsVisible);

                _errorBanner.Message.Should().BeNull();
                _confirmations.Select(confirmation => confirmation.Action).Should().Equal("Merge");
                bannerWithConflicts.Should().Be("Merging feature into main: 2 conflicts");
                bannerWithoutConflicts.Should().Be("Merging feature into main: no conflicts");
                canContinue.Should().BeTrue();
                _repository.RunGit(["log", "-1", "--format=%s"]).Trim().Should().Be("Merge branch 'feature'");
                _repository.RunGit(["log", "-1", "--format=%p"]).Trim().Split(' ').Should().HaveCount(2);
                File.ReadAllText(_repository.FullPath("a.txt")).Should().Be("main");
                File.ReadAllText(_repository.FullPath("b.txt")).Should().Be("feature");
                Close(window);
            },
            CancellationToken.None);

    [Fact]
    public Task MergeAndConflicts_Abort_EndsTheMerge() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                CommitDivergingBranches();
                _repository.StopOnConflict(_repository.Path, "merge", "feature");
                var (window, workspace) = ShowWindow();
                WaitUntil(() => workspace.Commit.Message.Length > 0);

                WindowInput.ChooseMenuItem(window, Key.R, Key.A);
                WaitUntil(() => !workspace.OperationBanner.IsVisible);

                _confirmations.Select(confirmation => confirmation.Action).Should().Equal("Abort");
                workspace.Changes.IsClean.Should().BeTrue();
                workspace.Commit.Message.Should().BeEmpty();
                Close(window);
            },
            CancellationToken.None);

    [Fact]
    public Task MergeAndConflicts_WithADeleteModifyConflict_TakesTheDeletion() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                _repository.CommitFile("d.txt", "base");
                _repository.RunGit(["switch", "--quiet", "-c", "feature"]);
                _repository.RunGit(["rm", "--quiet", "d.txt"]);
                _repository.RunGit(["commit", "--quiet", "-m", "Deleting d.txt"]);
                _repository.RunGit(["switch", "--quiet", "main"]);
                _repository.CommitFile("d.txt", "main");
                _repository.StopOnConflict(_repository.Path, "merge", "feature");
                var (window, workspace) = ShowWindow();
                WaitUntil(() => workspace.Diff.Lines.Count > 0);
                var diffText = workspace.Diff.Lines.Single().Text;
                var conflictText = workspace.Changes.ConflictedChanges.Single().ConflictText;
                WindowInput.FocusRow(window, "ConflictList", 0);

                WindowInput.ChooseMenuItem(window, Key.C, Key.T);
                WaitUntil(() => workspace.Changes.ConflictedCount == 0);

                diffText.Should().Be("* Unmerged path d.txt");
                conflictText.Should().Be("Deleted by them");
                File.Exists(_repository.FullPath("d.txt")).Should().BeFalse();
                _errorBanner.Message.Should().BeNull();
                Close(window);
            },
            CancellationToken.None);

    private void CommitDivergingBranches()
    {
        _repository.RunGit(["config", "core.autocrlf", "false"]);
        _repository.CommitFile("a.txt", "base");
        _repository.CommitFile("b.txt", "base");
        _repository.RunGit(["switch", "--quiet", "-c", "feature"]);
        _repository.CommitFile("a.txt", "feature");
        _repository.CommitFile("b.txt", "feature");
        _repository.RunGit(["switch", "--quiet", "main"]);
        _repository.CommitFile("a.txt", "main");
        _repository.CommitFile("b.txt", "main");
    }

    // Every question is answered with its action.
    private (MainWindow Window, WorkspaceViewModel Workspace) ShowWindow()
    {
        var viewModel = new MainWindowViewModel(
            new GitCliService(),
            new FakeFileDialogService(),
            new FakeFileWatcherService(),
            new FakeSettingsService(),
            new Dialogs(
                confirmation =>
                {
                    _confirmations.Add(confirmation);
                    return Task.FromResult(true);
                },
                (_, _) => Task.CompletedTask,
                _ => Task.CompletedTask,
                () => Task.FromResult<StashRequest?>(null)),
            TimeProvider.System,
            _errorBanner);
        var window = new MainWindow { Settings = new FakeSettingsService(), DataContext = viewModel };
        window.Show();
        var open = viewModel.OpenRecentCommand.ExecuteAsync(_repository.Path);
        WaitUntil(() => open.IsCompleted);
        return (window, viewModel.Workspace!);
    }

    // Closing the window leaves its view model open.
    // Disposing it stops the reads of the workspace before the folder is deleted.
    private static void Close(MainWindow window)
    {
        window.Close();
        ((MainWindowViewModel)window.DataContext!).Dispose();
    }

    // Git runs in other processes and its results reach the window through the dispatcher.
    private static void WaitUntil(Func<bool> condition)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            stopwatch.Elapsed.Should().BeLessThan(GitWait, "git should have finished");
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(1);
        }
    }
}
