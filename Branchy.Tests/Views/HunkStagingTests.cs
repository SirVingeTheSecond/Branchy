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
/// Drives the real window with the keyboard on a real repository.
/// </summary>
public sealed class HunkStagingTests : IDisposable
{
    private const string Path = "file.txt";
    private static readonly TimeSpan GitWait = TimeSpan.FromSeconds(20);

    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    // The file has two hunks: line 2 and line 11 changed.
    // Its rows are four header lines, the first hunk header, " 1", "-2" and "+two".
    // The second S stages the line that the selection moved to after the first.
    // Shift+Delete asks first and the answer is no.
    [Fact]
    public Task HunkStaging_WithKeyboardOnly_StagesTheSelectedLines() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                _repository.RunGit(["config", "core.autocrlf", "false"]);
                _repository.CommitFile(Path, "1\n2\n3\n4\n5\n6\n7\n8\n9\n10\n11\n12\n");
                const string WorkingTree = "1\ntwo\n3\n4\n5\n6\n7\n8\n9\n10\neleven\n12\n";
                _repository.WriteFile(Path, WorkingTree);
                var errorBanner = new ErrorBannerViewModel(new FakeLogService());
                var questions = new List<Confirmation>();
                var viewModel = new MainWindowViewModel(
                    new GitCliService(),
                    new FakeFileDialogService(),
                    new FakeFileWatcherService(),
                    new FakeSettingsService(),
                    new Dialogs(
                        confirmation =>
                        {
                            questions.Add(confirmation);
                            return Task.FromResult(false);
                        },
                        (_, _) => Task.CompletedTask,
                        _ => Task.CompletedTask,
                        () => Task.FromResult<StashRequest?>(null)),
                    TimeProvider.System,
                    errorBanner);
                var window = new MainWindow { Settings = new FakeSettingsService(), DataContext = viewModel };
                window.Show();
                var open = viewModel.OpenRecentCommand.ExecuteAsync(_repository.Path);
                WaitUntil(() => open.IsCompleted);
                var diff = viewModel.Workspace!.Diff;
                WindowInput.FocusRow(window, "UnstagedList", 0);
                WaitUntil(() => diff.Lines.Count > 0);
                var diffLines = window.FindControl<ListBox>("DiffLines")!;
                diffLines.ContainerFromIndex(0)!.Focus(NavigationMethod.Tab);

                for (var row = 0; row < 6; row++)
                {
                    WindowInput.Press(window, new KeyGesture(Key.Down));
                }

                WindowInput.Press(window, new KeyGesture(Key.Down, KeyModifiers.Shift));
                WindowInput.Press(window, new KeyGesture(Key.S));
                WaitUntil(() => diff.Lines.All(line => line.Text != "+two") && diff.Selection.SelectedItem?.Text == "-11");
                WindowInput.Press(window, new KeyGesture(Key.S));
                WaitUntil(() => diff.Lines.All(line => line.Text != "-11") && diff.Selection.SelectedItem?.Text == "+eleven");
                WindowInput.Press(window, new KeyGesture(Key.Delete, KeyModifiers.Shift));
                WaitUntil(() => !diff.DiscardLinesCommand.IsRunning);

                errorBanner.Message.Should().BeNull();
                var stagedLines = _repository.RunGit(["diff", "--cached"]).Split('\n');
                stagedLines.Should().Contain(["-2", "+two", "-11"]).And.NotContain("+eleven");
                questions.Should().Equal(new Confirmation($"Discard the selected lines of {Path}?", "Discard"));
                File.ReadAllText(_repository.FullPath(Path)).Should().Be(WorkingTree);
                window.Close();
            },
            CancellationToken.None);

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
