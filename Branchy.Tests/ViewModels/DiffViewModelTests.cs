using System.Text;
using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.Tests.Support;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class DiffViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new();

    private TemporaryGitRepository? _submodule;

    public void Dispose() => _submodule?.Dispose();

    // The command that changes the shown side is asked with every row selected.
    [Theory]
    [InlineData("modified file", true)]
    [InlineData("staged modification", true)]
    [InlineData("untracked file", false)]
    [InlineData("binary file", false)]
    [InlineData("submodule", false)]
    [InlineData("unstaged deletion", false)]
    [InlineData("staged rename", false)]
    [InlineData("staged type change", false)]
    [InlineData("conflicted file", false)]
    [InlineData("Latin-1 file", false)]
    [InlineData("read over the limit", false)]
    [InlineData("large diff", false)]
    [InlineData("large diff after Show diff", true)]
    public Task LineCommands_ForFileKind_AreEnabledOnlyForPartialText(string fileKind, bool isEnabled) => UIThread.Run(async () =>
    {
        using var repository = new TemporaryGitRepository();
        repository.RunGit(["config", "core.autocrlf", "false"]);
        var (path, isStaged) = ArrangeFile(repository, fileKind);
        using var workspace = new WorkspaceViewModel(
            await Repository.OpenAsync(new GitCliService(), repository.Path),
            new FakeFileWatcherService(),
            _ => Task.FromResult(false),
            (_, _) => Task.CompletedTask,
            TimeProvider.System,
            _context.ErrorBanner);
        var changes = isStaged ? workspace.Changes.StagedChanges : workspace.Changes.UnstagedChanges;

        await workspace.Diff.ShowAsync(changes.Single(change => change.Path == path));
        if (fileKind == "large diff after Show diff")
        {
            workspace.Diff.ShowLargeDiffCommand.Execute(null);
        }

        workspace.Diff.Selection.SelectAll();
        var command = isStaged ? workspace.Diff.UnstageLinesCommand : workspace.Diff.StageLinesCommand;
        _context.ErrorBanner.Message.Should().BeNull();
        command.CanExecute(null).Should().Be(isEnabled);
    });

    private (string Path, bool IsStaged) ArrangeFile(TemporaryGitRepository repository, string fileKind)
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
                _submodule = new TemporaryGitRepository();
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
                repository.WriteFile(Path, new string('x', DiffOutput.MaxDiffLength));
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
}
