using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Support;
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

    private readonly TemporaryGitRepository _gitRepository = new();

    public void Dispose() => _gitRepository.Dispose();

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
    public Task TakeSide_ForConflictKind_LeavesTheExpectedFile(string code, ConflictSide side, string? expectedContent) => UIThread.Run(async () =>
    {
        _gitRepository.RunGit(["config", "core.autocrlf", "false"]);
        ArrangeConflict(code);
        using var repository = await Repository.OpenAsync(new GitCliService(), _gitRepository.Path);
        var change = repository.Snapshot.Status.Changes.Single(change => change.Path == Path);

        await repository.RunAsync(GitOperation.TakeSide(change, side), TestContext.Current.CancellationToken);

        _gitRepository.RunGit(["ls-files", "--unmerged", "--", Path]).Should().BeEmpty();
        var fullPath = _gitRepository.FullPath(Path);
        (File.Exists(fullPath) ? File.ReadAllText(fullPath) : null).Should().Be(expectedContent);
    });

    // Git detects a rename of a file with the same content on both sides.
    // Two different renames of x.txt make f.txt added by the side that renamed x.txt to it.
    private void ArrangeConflict(string code)
    {
        var (basePath, ours, theirs) = code switch
        {
            "UU" => (Path, Change.Write("ours"), Change.Write("theirs")),
            "AA" => ("x.txt", Change.Write("ours"), Change.Write("theirs")),
            "DD" => (Path, Change.Move("o.txt"), Change.Move("t.txt")),
            "AU" => ("x.txt", Change.Move(Path), Change.Move("g.txt")),
            "UA" => ("x.txt", Change.Move("g.txt"), Change.Move(Path)),
            "DU" => (Path, Change.Delete, Change.Write("theirs")),
            "UD" => (Path, Change.Write("ours"), Change.Delete),
            _ => throw new ArgumentOutOfRangeException(nameof(code), code, "No arrangement for this code.")
        };
        _gitRepository.CommitFile(basePath, "base");
        _gitRepository.RunGit(["switch", "-c", "other"]);
        Commit(basePath, theirs);
        _gitRepository.RunGit(["switch", "main"]);
        Commit(basePath, ours);
        _gitRepository.StopOnConflict(_gitRepository.Path, "merge", "other");
        _gitRepository.RunGit(["status", "--porcelain=v2", "--", Path]).Should().StartWith($"u {code} ");
    }

    private void Commit(string basePath, Change change)
    {
        if (change.Content is { } content)
        {
            _gitRepository.CommitFile(Path, content);
            return;
        }

        _gitRepository.RunGit(change.NewPath is { } newPath ? ["mv", basePath, newPath] : ["rm", "--quiet", basePath]);
        _gitRepository.RunGit(["commit", "-m", "Moving or deleting the base file"]);
    }

    private record Change(string? Content, string? NewPath)
    {
        public static Change Delete { get; } = new(null, null);

        public static Change Write(string content) => new(content, null);

        public static Change Move(string newPath) => new(null, newPath);
    }
}
