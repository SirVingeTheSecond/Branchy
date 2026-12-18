using System.Text;
using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class DiffViewModelTests : IDisposable
{
    // Git fails this way when a write removed the file after the status listed it.
    private const string DiffFailure = "Unable to stat 'first.txt'";

    private static readonly FileChange FirstFile = new("first.txt", FileChangeKind.Modified, IsStaged: false);
    private static readonly FileChange SecondFile = new("second.txt", FileChangeKind.Modified, IsStaged: false);

    private readonly ViewModelTestContext _context = new();

    // The repository a submodule case adds as its submodule.
    private TempGitRepository? _submodule;

    public void Dispose() => _submodule?.Dispose();

    [Fact]
    public Task ShowAsync_WithASlowerEarlierSelection_ShowsTheLaterSelection() => UiThread.Run(async () =>
    {
        _context.Git.Status = _context.Git.Status with { Changes = [FirstFile, SecondFile] };
        using var workspace = await _context.OpenWorkspaceAsync();
        var slowFirstDiff = new TaskCompletionSource<string>();
        _context.Git.HoldNextDiff = slowFirstDiff;

        var firstLoad = workspace.Diff.ShowAsync(workspace.Changes.UnstagedChanges[0].Source);
        _context.Git.Diff = DiffOf(SecondFile.Path);
        await workspace.Diff.ShowAsync(workspace.Changes.UnstagedChanges[1].Source);
        slowFirstDiff.SetResult(DiffOf(FirstFile.Path));
        await firstLoad;

        workspace.Diff.Lines[0].Text.Should().Be(DiffOf(SecondFile.Path).Split('\n')[0]);
    });

    // A pull takes the remote lock as well as the index lock.
    // Both read the status again when they end and the selected file's diff is read again then.
    [Theory]
    [InlineData("stage")]
    [InlineData("pull")]
    public async Task ShowAsync_WithADiffThatFailsDuringAWriteThatReadsTheStatus_ShowsTheDiffAfterTheWriteWithoutAnError(string write)
    {
        var operation = write == "stage" ? GitOperation.Stage(FirstFile) : GitOperation.Pull;
        using var workspace = await OpenWorkspaceWithFirstFileSelectedAsync();

        await FailTheDiffDuringAsync(workspace, operation);

        _context.ErrorBanner.Message.Should().BeNull();
        workspace.Diff.Lines[^1].Text.Should().Be("+written");
    }

    // Creating a branch reads only the branches and the head again.
    [Fact]
    public async Task ShowAsync_WithADiffThatFailsDuringAWriteThatReadsNoStatus_ReportsTheFailure()
    {
        using var workspace = await OpenWorkspaceWithFirstFileSelectedAsync();

        await FailTheDiffDuringAsync(workspace, GitOperation.CreateBranch("topic", Repository.HeadRevision));

        _context.ErrorBanner.Message.Should().Be(DiffFailure);
    }

    // The second press comes as soon as the first command finishes, as a key held down does.
    [Fact]
    public Task StageLinesCommand_PressedTwice_StagesTheNextChangedLine() => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        repository.RunGit(["config", "core.autocrlf", "false"]);
        repository.CommitFile("file.txt", "1\n2\n3\n");
        repository.WriteFile("file.txt", "1\ntwo\n3\n");
        using var workspace = new WorkspaceViewModel(
            await Repository.OpenAsync(new GitCliService(), repository.Path),
            new FakeFileWatcherService(),
            _context.Dialogs,
            TimeProvider.System,
            _context.ErrorBanner);
        await workspace.History.LatestLoad;
        var change = workspace.Changes.UnstagedChanges.Single();
        workspace.Changes.SelectedUnstagedChange = change;
        await workspace.Diff.ShowAsync(change.Source);
        workspace.Diff.Selection.Select(workspace.Diff.Lines.ToList().FindIndex(row => row.IsRemoved));

        foreach (var press in Enumerable.Range(0, 2))
        {
            workspace.Diff.StageLinesCommand.CanExecute(null).Should().BeTrue();
            await workspace.Diff.StageLinesCommand.ExecuteAsync(null);
        }

        _context.ErrorBanner.Message.Should().BeNull();
        repository.RunGit(["diff", "--cached"]).Should().Contain("-2").And.Contain("+two");
    });

    // Every line operation of the file is offered only when the rule allows it.
    // The command that changes the shown side is asked with every row selected.
    [Theory]
    [InlineData("modified file", true)]
    [InlineData("staged modification", true)]
    [InlineData("untracked file", false)]
    [InlineData("binary file", false)]
    [InlineData("submodule", false)]
    [InlineData("staged deletion", false)]
    [InlineData("unstaged deletion", false)]
    [InlineData("staged rename", false)]
    [InlineData("staged type change", false)]
    [InlineData("conflicted file", false)]
    [InlineData("Latin-1 file", false)]
    [InlineData("read over the limit", false)]
    [InlineData("large diff", false)]
    [InlineData("large diff after Show diff", true)]
    [InlineData("commit file", false)]
    public Task LineCommands_ForFileKind_AreEnabledOnlyForPartialText(string fileKind, bool isEnabled) => UiThread.Run(async () =>
    {
        using var repository = new TempGitRepository();
        repository.RunGit(["config", "core.autocrlf", "false"]);
        var (path, isStaged) = ArrangeFile(repository, fileKind);
        using var workspace = new WorkspaceViewModel(
            await Repository.OpenAsync(new GitCliService(), repository.Path),
            new FakeFileWatcherService(),
            _context.Dialogs,
            TimeProvider.System,
            _context.ErrorBanner);
        await workspace.History.LatestLoad;
        await workspace.CommitFiles.LatestLoad;
        IEnumerable<FileChangeViewModel> changes = isStaged
            ? workspace.Changes.StagedChanges
            : [.. workspace.Changes.UnstagedChanges, .. workspace.Changes.ConflictedChanges];
        var source = fileKind == "commit file"
            ? workspace.CommitFiles.SelectedFile!.Source
            : changes.Single(change => change.Path == path).Source;

        await workspace.Diff.ShowAsync(source);
        if (fileKind == "large diff after Show diff")
        {
            workspace.Diff.ShowLargeDiffCommand.Execute(null);
        }

        workspace.Diff.Selection.SelectAll();
        var command = isStaged ? workspace.Diff.UnstageLinesCommand : workspace.Diff.StageLinesCommand;
        _context.ErrorBanner.Message.Should().BeNull();
        command.CanExecute(null).Should().Be(isEnabled);
    });

    // Returns the path of the file and whether its change is staged.
    private (string Path, bool IsStaged) ArrangeFile(TempGitRepository repository, string fileKind)
    {
        const string Path = "file.txt";
        switch (fileKind)
        {
            case "modified file":
                repository.CommitFile(Path, "a\nb\n");
                repository.WriteFile(Path, "a\nB\n");
                return (Path, false);
            case "staged modification":
                repository.CommitFile(Path, "a\nb\n");
                repository.WriteFile(Path, "a\nB\n");
                repository.RunGit(["add", Path]);
                return (Path, true);
            case "untracked file":
                repository.WriteFile(Path, "a\n");
                return (Path, false);
            case "binary file":
                repository.CommitFile(Path, "a\0b");
                repository.WriteFile(Path, "a\0c");
                return (Path, false);
            case "submodule":
                _submodule = new TempGitRepository();
                _submodule.CommitFile("first.txt", "a\n");
                _submodule.CommitFile("second.txt", "b\n");
                repository.RunGit(["-c", "protocol.file.allow=always", "submodule", "--quiet", "add", _submodule.Path, "sub"]);
                repository.RunGit(["commit", "--quiet", "-m", "Adding sub"]);
                repository.RunGit(["-C", "sub", "checkout", "--quiet", "HEAD~1"]);
                return ("sub", false);
            case "staged deletion":
                repository.CommitFile(Path, "a\n");
                repository.RunGit(["rm", "--quiet", Path]);
                return (Path, true);
            case "unstaged deletion":
                repository.CommitFile(Path, "a\n");
                File.Delete(repository.FullPath(Path));
                return (Path, false);
            case "staged rename":
                repository.CommitFile(Path, "a\nb\nc\n");
                repository.RunGit(["mv", Path, "renamed.txt"]);
                return ("renamed.txt", true);
            case "staged type change":
                // A symbolic link is written into the index directly because Windows does not create one by default.
                repository.CommitFile(Path, "a\n");
                repository.WriteFile("link-target.txt", "target");
                var linkTarget = repository.RunGit(["hash-object", "-w", "link-target.txt"]).Trim();
                repository.RunGit(["update-index", "--cacheinfo", $"120000,{linkTarget},{Path}"]);
                return (Path, true);
            case "conflicted file":
                repository.CommitConflictingBranches();
                repository.StopOnConflict(repository.Path, "merge", "other");
                return (Path, false);
            case "Latin-1 file":
                repository.CommitFile(Path, "a\n");
                File.WriteAllBytes(repository.FullPath(Path), Encoding.Latin1.GetBytes("caf\u00e9\n"));
                return (Path, false);
            case "read over the limit":
                repository.CommitFile(Path, "a\n");
                repository.WriteFile(Path, new string('x', DiffRead.MaxDiffLength));
                return (Path, false);
            case "commit file":
                repository.CommitFile(Path, "a\nb\n");
                repository.CommitFile(Path, "a\nB\n");
                return (Path, false);
            case "large diff" or "large diff after Show diff":
                repository.CommitFile(Path, NumberedLines("line", DiffViewModel.MaxChangedLines / 2 + 1));
                repository.WriteFile(Path, NumberedLines("LINE", DiffViewModel.MaxChangedLines / 2 + 1));
                return (Path, false);
            default:
                throw new ArgumentOutOfRangeException(nameof(fileKind), fileKind, "No arrangement for this file kind.");
        }
    }

    private static string NumberedLines(string text, int count) =>
        string.Concat(Enumerable.Range(1, count).Select(number => $"{text} {number}\n"));

    private async Task<WorkspaceViewModel> OpenWorkspaceWithFirstFileSelectedAsync()
    {
        _context.Git.Status = _context.Git.Status with { Changes = [FirstFile] };
        _context.Git.Diff = DiffOf(FirstFile.Path);
        var workspace = await _context.OpenWorkspaceAsync();
        await workspace.History.LatestLoad;
        workspace.Changes.SelectedUnstagedChange = workspace.Changes.UnstagedChanges[0];
        return workspace;
    }

    // The diff read fails while the write waits.
    // The write then changes the diff of the file.
    private async Task FailTheDiffDuringAsync(WorkspaceViewModel workspace, GitOperation operation)
    {
        var failingDiff = new TaskCompletionSource<string>();
        _context.Git.HoldNextDiff = failingDiff;
        var heldWrite = new TaskCompletionSource();
        _context.Git.HoldNextCommand = heldWrite;
        var running = workspace.Repository.RunAsync(operation, TestContext.Current.CancellationToken);
        var failingShow = workspace.Diff.ShowAsync(workspace.Changes.SelectedChange?.Source);

        failingDiff.SetException(new GitException(DiffFailure));
        await failingShow;
        _context.Git.Diff = DiffOf(FirstFile.Path).Replace("+after", "+written", StringComparison.Ordinal);
        heldWrite.SetResult();
        await running;
    }

    private static string DiffOf(string path) =>
        $"diff --git a/{path} b/{path}\n--- a/{path}\n+++ b/{path}\n@@ -1 +1 @@\n-before\n+after\n";
}
