using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

/// <summary>
/// Resolves real conflicts that a merge of the branch "other" into main stopped on.
/// Main is our side and other is their side.
/// </summary>
public class ConflictOperationTests : IDisposable
{
    private const string Path = "f.txt";

    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    // The code is the XY field git status prints for f.txt.
    // A null content means that f.txt is gone.
    // In the rename cases the content is the one of the renamed file.
    [Theory]
    [InlineData("UU", ConflictSide.Ours, "ours")]
    [InlineData("UU", ConflictSide.Theirs, "theirs")]
    [InlineData("AA", ConflictSide.Ours, "ours")]
    [InlineData("AA", ConflictSide.Theirs, "theirs")]
    [InlineData("DD", ConflictSide.Ours, null)]
    [InlineData("DD", ConflictSide.Theirs, null)]
    [InlineData("AU", ConflictSide.Ours, "base")]
    [InlineData("AU", ConflictSide.Theirs, null)]
    [InlineData("UA", ConflictSide.Ours, null)]
    [InlineData("UA", ConflictSide.Theirs, "base")]
    [InlineData("DU", ConflictSide.Ours, null)]
    [InlineData("DU", ConflictSide.Theirs, "theirs")]
    [InlineData("UD", ConflictSide.Ours, "ours")]
    [InlineData("UD", ConflictSide.Theirs, null)]
    [InlineData("UU binary", ConflictSide.Theirs, "theirs\0")]
    public Task TakeSide_ForConflictKind_LeavesTheExpectedFile(string code, ConflictSide side, string? expectedContent) => UiThread.Run(async () =>
    {
        _repository.RunGit(["config", "core.autocrlf", "false"]);
        ArrangeConflict(code);
        using var repository = await Repository.OpenAsync(new GitCliService(), _repository.Path);
        var change = repository.Snapshot.Status.Changes.Single(change => change.Path == Path);

        await repository.RunAsync(GitOperation.TakeSide(change, side), TestContext.Current.CancellationToken);

        _repository.RunGit(["ls-files", "--unmerged", "--", Path]).Should().BeEmpty();
        var fullPath = _repository.FullPath(Path);
        (File.Exists(fullPath) ? File.ReadAllText(fullPath) : null).Should().Be(expectedContent);
    });

    // Git runs the tool's command line with sh and sets MERGED to the file.
    [Fact]
    public Task ResolveInMergeTool_WithAToolThatWritesTheFile_ResolvesIt() => UiThread.Run(async () =>
    {
        ArrangeConflict("UU");
        _repository.RunGit(["config", "merge.tool", "fake"]);
        _repository.RunGit(["config", "mergetool.fake.cmd", "echo resolved > \"$MERGED\""]);
        _repository.RunGit(["config", "mergetool.fake.trustExitCode", "true"]);
        using var repository = await Repository.OpenAsync(new GitCliService(), _repository.Path);
        var change = repository.Snapshot.Status.Changes.Single();

        await repository.RunAsync(GitOperation.ResolveInMergeTool(change), TestContext.Current.CancellationToken);

        repository.Snapshot.Status.Changes.Should().NotContain(change => change.Conflict != null);
        File.ReadAllText(_repository.FullPath(Path)).Trim().Should().Be("resolved");
    });

    // A tool that leaves the file as it was makes git ask "Was the merge successful?" on standard input.
    // The run fails or succeeds but has to end.
    [Fact]
    public Task ResolveInMergeTool_WithAToolThatChangesNothing_EndsWithoutHanging() => UiThread.Run(async () =>
    {
        ArrangeConflict("UU");
        _repository.RunGit(["config", "merge.tool", "fake"]);
        _repository.RunGit(["config", "mergetool.fake.cmd", "true"]);
        _repository.RunGit(["config", "mergetool.fake.trustExitCode", "false"]);
        using var repository = await Repository.OpenAsync(new GitCliService(), _repository.Path);
        var run = repository.RunAsync(GitOperation.ResolveInMergeTool(repository.Snapshot.Status.Changes.Single()), TestContext.Current.CancellationToken);

        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken));

        finished.Should().BeSameAs(run);
    });

    // Git detects a rename of a file with the same content on both sides.
    // Two different renames of x.txt make f.txt added by the side that renamed x.txt to it.
    private void ArrangeConflict(string code)
    {
        var suffix = code.EndsWith("binary", StringComparison.Ordinal) ? "\0" : string.Empty;
        var (basePath, ours, theirs) = code[..2] switch
        {
            "UU" => (Path, Change.Write("ours" + suffix), Change.Write("theirs" + suffix)),
            "AA" => ("x.txt", Change.Write("ours"), Change.Write("theirs")),
            "DD" => (Path, Change.Move("o.txt"), Change.Move("t.txt")),
            "AU" => ("x.txt", Change.Move(Path), Change.Move("g.txt")),
            "UA" => ("x.txt", Change.Move("g.txt"), Change.Move(Path)),
            "DU" => (Path, Change.Delete, Change.Write("theirs")),
            "UD" => (Path, Change.Write("ours"), Change.Delete),
            _ => throw new ArgumentOutOfRangeException(nameof(code), code, "No arrangement for this code.")
        };
        _repository.CommitFile(basePath, "base");
        _repository.RunGit(["switch", "-c", "other"]);
        Commit(basePath, theirs);
        _repository.RunGit(["switch", "main"]);
        Commit(basePath, ours);
        _repository.StopOnConflict(_repository.Path, "merge", "other");
        _repository.RunGit(["status", "--porcelain=v2", "--", Path]).Should().StartWith($"u {code[..2]} ");
    }

    // A written change writes f.txt.
    // A move renames the base file and a delete deletes it.
    private void Commit(string basePath, Change change)
    {
        if (change.Content is { } content)
        {
            _repository.CommitFile(Path, content);
            return;
        }

        _repository.RunGit(change.NewPath is { } newPath ? ["mv", basePath, newPath] : ["rm", "--quiet", basePath]);
        _repository.RunGit(["commit", "-m", "Moving or deleting the base file"]);
    }

    private record Change(string? Content, string? NewPath)
    {
        public static Change Delete { get; } = new(null, null);

        public static Change Write(string content) => new(content, null);

        public static Change Move(string newPath) => new(null, newPath);
    }
}
