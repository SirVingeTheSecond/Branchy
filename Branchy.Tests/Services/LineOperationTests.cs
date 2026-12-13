using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

/// <summary>
/// Stages, unstages and discards selected lines with the real git in temporary repositories.
/// </summary>
public class LineOperationTests : IDisposable
{
    private const string DefaultPath = "file.txt";
    private const string HunkHeaderSelector = "@@";

    private readonly GitCliService _git = new();
    private readonly TemporaryGitRepository _gitRepository = new();

    public void Dispose() => _gitRepository.Dispose();

    public enum LineOperation
    {
        Stage,
        Unstage,
        Discard
    }

    /// <param name="Head">The committed file, or null for a repository without a commit.</param>
    /// <param name="ExpectedIndex">The staged file afterwards, or null when the index has no such file.</param>
    /// <param name="Selected">Each selected line as its first character and its text without a carriage return.
    /// A hunk header is "@@" and the index of its hunk.</param>
    /// <param name="Settings">Git settings of the repository such as "core.autocrlf=true".</param>
    public record Case(
        string? Head,
        string Index,
        string WorkingTree,
        LineOperation Operation,
        string[] Selected,
        string? ExpectedIndex,
        string ExpectedWorkingTree,
        string Path = DefaultPath,
        string[]? Settings = null);

    private static readonly Dictionary<string, Case> Cases = new()
    {
        // git-gui's comment at diff.tcl:706-761.
        ["git-gui's old 1 to new 1 out of a two-line replacement"] = new(
            "old 1\nold 2\n", "old 1\nold 2\n", "new 1\nnew 2\n", LineOperation.Stage, ["-old 1", "+new 1"],
            "new 1\nold 2\n", "new 1\nnew 2\n"),
        ["both additions of a two-line replacement"] = new(
            "old 1\nold 2\n", "old 1\nold 2\n", "new 1\nnew 2\n", LineOperation.Stage, ["+new 1", "+new 2"],
            "new 1\nnew 2\nold 1\nold 2\n", "new 1\nnew 2\n"),
        ["one line of the first hunk and the second hunk after it"] = new(
            Lines(1, 12), Lines(1, 12), "1\nA\nB\n" + Lines(2, 10) + "Y\n12\n", LineOperation.Stage, ["+A", "-11", "+Y"],
            "1\nA\n" + Lines(2, 10) + "Y\n12\n", "1\nA\nB\n" + Lines(2, 10) + "Y\n12\n"),
        ["the second hunk by its header"] = new(
            Lines(1, 12), Lines(1, 12), "1\ntwo\n" + Lines(3, 10) + "eleven\n12\n", LineOperation.Stage, ["@@1"],
            Lines(1, 10) + "eleven\n12\n", "1\ntwo\n" + Lines(3, 10) + "eleven\n12\n"),
        ["unstage one line"] = new(
            "a\nb\nc\n", "a\nB\nc\nd\n", "a\nB\nc\nd\n", LineOperation.Unstage, ["+d"],
            "a\nB\nc\n", "a\nB\nc\nd\n"),
        ["discard one line"] = new(
            "a\nb\nc\n", "a\nb\nc\n", "a\nB\nc\nd\n", LineOperation.Discard, ["+d"],
            "a\nb\nc\n", "a\nB\nc\n"),
        ["stage an addition after a last line that gains a newline"] = new(
            "a\nb", "a\nb", "a\nb\nc\nd", LineOperation.Stage, ["+c"],
            "a\nb\nc\n", "a\nb\nc\nd"),
        ["stage an addition that git-gui moves before a removed last line without newline"] = new(
            "a\nb", "a\nb", "a\nc", LineOperation.Stage, ["+c"],
            "a\nc\nb", "a\nc"),
        ["stage only the removal of a last line without newline"] = new(
            "a\nb", "a\nb", "x\na\n", LineOperation.Stage, ["-b"],
            "a\n", "x\na\n"),
        ["unstage only the removal of a last line without newline"] = new(
            "a\nb", "x\na\n", "x\na\n", LineOperation.Unstage, ["-b"],
            "x\na\nb", "x\na\n"),
        ["file name with a space and a letter above 127"] = new(
            "a\nb\n", "a\nb\n", "a\nB\nc\n", LineOperation.Stage, ["-b", "+B"],
            "a\nB\n", "a\nB\nc\n", Path: "dir/\u00e4 file.txt"),
        ["trailing space with apply.whitespace=error"] = new(
            "a\n", "a\n", "a \nb\n", LineOperation.Stage, ["-a", "+a "],
            "a \n", "a \nb\n", Settings: ["apply.whitespace=error"]),
        ["CRLF lines without autocrlf"] = new(
            "a\r\nb\r\n", "a\r\nb\r\n", "a\r\nB\r\nb\r\nC\r\n", LineOperation.Stage, ["+B"],
            "a\r\nB\r\nb\r\n", "a\r\nB\r\nb\r\nC\r\n"),
        ["discard with autocrlf=true"] = new(
            "a\r\nb\r\n", "a\r\nb\r\n", "a\r\nb\r\nc\r\nd\r\n", LineOperation.Discard, ["+c"],
            "a\nb\n", "a\r\nb\r\nd\r\n", Settings: ["core.autocrlf=true"]),
        ["unstage one line before the first commit"] = new(
            null, "a\nb\n", "a\nb\n", LineOperation.Unstage, ["+b"],
            "a\n", "a\nb\n"),
        ["unstage every line of a new file"] = new(
            null, "a\nb\n", "a\nb\n", LineOperation.Unstage, ["+a", "+b"],
            null, "a\nb\n")
    };

    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(CaseNames))]
    public Task RunAsync_WithLineSelection_LeavesTheExpectedFiles(string caseName) => UIThread.Run(async () =>
    {
        var lineCase = Cases[caseName];
        Arrange(lineCase);
        var isStaged = lineCase.Operation == LineOperation.Unstage;
        var change = new FileChange(lineCase.Path, lineCase.Head is null ? FileChangeKind.Added : FileChangeKind.Modified, isStaged);
        var repository = await Repository.OpenAsync(_git, _gitRepository.Path);
        var output = await repository.GetDiffAsync(new DiffSource.WorkingTreeFile(change), TestContext.Current.CancellationToken);
        var diff = DiffParser.Parse(output.Text).Single();
        var selection = LineSelection.Of(diff, lineCase.Selected.Select(line => Find(diff, line)));

        await repository.RunAsync(OperationOf(lineCase.Operation, change, output.Text, selection), TestContext.Current.CancellationToken);

        var staged = _gitRepository.RunGit(["ls-files", "--", lineCase.Path]).Length == 0 ? null : _gitRepository.RunGit(["show", $":{lineCase.Path}"]);
        staged.Should().Be(lineCase.ExpectedIndex);
        (await File.ReadAllTextAsync(_gitRepository.FullPath(lineCase.Path), TestContext.Current.CancellationToken)).Should().Be(lineCase.ExpectedWorkingTree);
    });

    [Fact]
    public Task RunAsync_WithLineOperationOnChangedFile_RefusesAndLeavesTheIndex() => UIThread.Run(async () =>
    {
        _gitRepository.RunGit(["config", "core.autocrlf", "false"]);
        _gitRepository.CommitFile(DefaultPath, "a\nb\n");
        _gitRepository.WriteFile(DefaultPath, "a\nB\nc\n");
        var change = new FileChange(DefaultPath, FileChangeKind.Modified, IsStaged: false);
        var repository = await Repository.OpenAsync(_git, _gitRepository.Path);
        var shown = await repository.GetDiffAsync(new DiffSource.WorkingTreeFile(change), TestContext.Current.CancellationToken);
        var diff = DiffParser.Parse(shown.Text).Single();
        var selection = LineSelection.Of(diff, [Find(diff, "+c")]);
        _gitRepository.WriteFile(DefaultPath, "a\nB\nC\nc\n");

        var stage = () => repository.RunAsync(GitOperation.StageLines(change, shown.Text, selection), TestContext.Current.CancellationToken);

        await stage.Should().ThrowAsync<InvalidOperationException>().WithMessage($"The diff of {DefaultPath} changed after it was shown.*");
        _gitRepository.RunGit(["diff", "--cached", "--name-only"]).Should().BeEmpty();
    });

    private void Arrange(Case lineCase)
    {
        foreach (var setting in lineCase.Settings ?? ["core.autocrlf=false"])
        {
            var (name, value) = (setting.Split('=')[0], setting.Split('=')[1]);
            _gitRepository.RunGit(["config", name, value]);
        }

        if (lineCase.Head is { } head)
        {
            _gitRepository.CommitFile(lineCase.Path, head);
        }

        _gitRepository.WriteFile(lineCase.Path, lineCase.Index);
        _gitRepository.RunGit(["add", "--", lineCase.Path]);
        _gitRepository.WriteFile(lineCase.Path, lineCase.WorkingTree);
    }

    private static GitOperation OperationOf(LineOperation operation, FileChange change, string shownDiff, LineSelection selection) => operation switch
    {
        LineOperation.Stage => GitOperation.StageLines(change, shownDiff, selection),
        LineOperation.Unstage => GitOperation.UnstageLines(change, shownDiff, selection),
        LineOperation.Discard => GitOperation.DiscardLines(change, shownDiff, selection),
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown line operation.")
    };

    // Finds the one hunk line with this first character and text.
    private static (int HunkIndex, int? LineIndex) Find(FileDiff diff, string selected)
    {
        if (selected.StartsWith(HunkHeaderSelector))
        {
            return (int.Parse(selected[HunkHeaderSelector.Length..]), null);
        }

        var matches =
            from hunkIndex in Enumerable.Range(0, diff.Hunks.Count)
            from lineIndex in Enumerable.Range(0, diff.Hunks[hunkIndex].Lines.Count)
            let line = diff.Hunks[hunkIndex].Lines[lineIndex]
            where DiffLinePrefix.Of(line.Kind) + line.Text.TrimEnd('\r') == selected
            select ((int HunkIndex, int? LineIndex))(hunkIndex, lineIndex);
        return matches.Single();
    }

    // The numbers from first to last, one per line.
    private static string Lines(int first, int last) =>
        string.Concat(Enumerable.Range(first, last - first + 1).Select(number => $"{number}\n"));
}
