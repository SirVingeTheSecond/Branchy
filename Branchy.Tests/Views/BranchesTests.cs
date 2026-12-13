using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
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
/// Drives the real window and its real dialogs with the keyboard on a real repository with a bare remote.
/// </summary>
public sealed class BranchesTests : IDisposable
{
    private static readonly TimeSpan GitWait = TimeSpan.FromSeconds(20);
    private static readonly KeyGesture Enter = new(Key.Enter);
    private static readonly KeyGesture ShiftTab = new(Key.Tab, KeyModifiers.Shift);
    private static readonly KeyGesture ShiftDelete = new(Key.Delete, KeyModifiers.Shift);
    private static readonly KeyGesture SelectAll = new(Key.A, KeyModifiers.Control);

    private readonly TempGitRepository _remote = new(isBare: true);
    private readonly TempGitRepository _repository = new();
    private readonly TempGitRepository _otherClone = new();

    public void Dispose()
    {
        _otherClone.Dispose();
        _repository.Dispose();
        _remote.Dispose();
    }

    // "unmerged" has a commit that no other branch has and asks a second time before it goes.
    // Each question starts on Cancel and Shift+Tab moves to the action button.
    [Fact]
    public Task Branches_WithKeyboardOnly_FetchCreateRenameAndDelete() =>
        HeadlessTestApp.Session.Dispatch(
            () =>
            {
                _repository.RunGit(["remote", "add", "origin", _remote.Path]);
                _repository.CommitFile("file.txt", "content");
                _repository.RunGit(["push", "--set-upstream", "origin", "main"]);
                _repository.RunGit(["switch", "-c", "unmerged"]);
                _repository.CommitFile("unmerged.txt", "content");
                _repository.RunGit(["switch", "main"]);
                var errorBanner = new ErrorBannerViewModel(new FakeLogService());
                MainWindow? window = null;
                var viewModel = new MainWindowViewModel(
                    new GitCliService(),
                    new FakeFileDialogService(),
                    new FakeFileWatcherService(),
                    new FakeSettingsService(),
                    new Dialogs(
                        confirmation => ConfirmWindow.AskAsync(window!, confirmation),
                        (request, submit) => BranchNameWindow.AskAsync(window!, request, submit),
                        _ => Task.CompletedTask,
                        () => Task.FromResult<StashRequest?>(null)),
                    TimeProvider.System,
                    errorBanner);
                window = new MainWindow { Settings = new FakeSettingsService(), DataContext = viewModel };
                window.Show();
                var open = viewModel.OpenRecentCommand.ExecuteAsync(_repository.Path);
                WaitUntil(() => open.IsCompleted);
                var branches = viewModel.Workspace!.Branches;
                _otherClone.RunGit(["pull", _remote.Path, "main"]);
                _otherClone.RunGit(["push", _remote.Path, "HEAD:refs/heads/fromremote"]);

                WindowInput.Press(window, Shortcuts.Fetch);
                WaitUntil(() => HasBranch(branches, "origin/fromremote"));

                WindowInput.Press(window, Shortcuts.NewBranch);
                var nameWindow = WaitForDialog<BranchNameWindow>(window);
                nameWindow.KeyTextInput("bad name");
                WindowInput.Press(nameWindow, Enter);
                var refusal = nameWindow.FindControl<TextBlock>("RefusalText")!;
                WaitUntil(() => refusal.IsVisible);
                refusal.Text.Should().Be("bad name is not a valid branch name.");
                WindowInput.Press(nameWindow, SelectAll);
                nameWindow.KeyTextInput("topic");
                WindowInput.Press(nameWindow, Enter);
                WaitUntil(() => !nameWindow.IsVisible && CurrentBranch(branches) == "topic");

                WindowInput.FocusRow(window, "BranchList", RowOf(branches, "topic"));
                WindowInput.Press(window, new KeyGesture(Key.F2));
                nameWindow = WaitForDialog<BranchNameWindow>(window);
                nameWindow.KeyTextInput("topic2");
                WindowInput.Press(nameWindow, Enter);
                WaitUntil(() => !nameWindow.IsVisible && CurrentBranch(branches) == "topic2");

                WindowInput.FocusRow(window, "BranchList", RowOf(branches, "main"));
                WindowInput.Press(window, Enter);
                WaitUntil(() => CurrentBranch(branches) == "main");

                DeleteWithKeys(window, branches, "topic2", questions: 1);
                DeleteWithKeys(window, branches, "unmerged", questions: 2);
                DeleteWithKeys(window, branches, "origin/fromremote", questions: 1);

                errorBanner.Message.Should().BeNull();
                _remote.RunGit(["branch", "--list"]).Should().NotContain("fromremote");
                window.Close();
            },
            CancellationToken.None);

    private static void DeleteWithKeys(Window window, BranchesViewModel branches, string name, int questions)
    {
        WindowInput.FocusRow(window, "BranchList", RowOf(branches, name));
        WindowInput.Press(window, ShiftDelete);
        for (var question = 0; question < questions; question++)
        {
            var confirmWindow = WaitForDialog<ConfirmWindow>(window);
            WindowInput.Press(confirmWindow, ShiftTab);
            WindowInput.Press(confirmWindow, Enter);
            WaitUntil(() => !confirmWindow.IsVisible);
        }

        WaitUntil(() => !HasBranch(branches, name));
    }

    private static bool HasBranch(BranchesViewModel branches, string name) => branches.Branches.Any(branch => branch.Name == name);

    private static int RowOf(BranchesViewModel branches, string name) =>
        branches.Branches.ToList().FindIndex(branch => branch.Name == name);

    private static string? CurrentBranch(BranchesViewModel branches) => branches.Branches.FirstOrDefault(branch => branch.IsCurrent)?.Name;

    private static TDialog WaitForDialog<TDialog>(Window owner)
        where TDialog : Window
    {
        WaitUntil(() => owner.OwnedWindows.OfType<TDialog>().Any(dialog => dialog.IsVisible));
        return owner.OwnedWindows.OfType<TDialog>().Single(dialog => dialog.IsVisible);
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
