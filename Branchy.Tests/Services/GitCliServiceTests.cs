using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitCliServiceTests : IDisposable
{
    private readonly GitCliService _git = new();
    private readonly TemporaryGitRepository _gitRepository = new();

    public void Dispose() => _gitRepository.Dispose();

    [Fact]
    public async Task GetRepositoryRootAsync_WithASubfolder_ReturnsTheWorkingTreeRoot()
    {
        _gitRepository.WriteFile("src/file.txt", "content");

        var root = await _git.GetRepositoryRootAsync(_gitRepository.FullPath("src"));

        root.Should().Be(Path.GetFullPath(_gitRepository.Path));
    }

    [Fact]
    public async Task GetRepositoryRootAsync_WithAFolderOutsideARepository_Throws()
    {
        var folder = Directory.CreateTempSubdirectory("branchy-plain-");
        try
        {
            var getRoot = () => _git.GetRepositoryRootAsync(folder.FullName);

            await getRoot.Should().ThrowAsync<GitException>();
        }
        finally
        {
            folder.Delete();
        }
    }

    [Fact]
    public async Task StageAsync_WhileAnotherProcessBrieflyHoldsTheIndexLock_StagesAfterTheLockIsGone()
    {
        _gitRepository.CommitFile("file.txt", "before");
        _gitRepository.WriteFile("file.txt", "after");
        var lockFile = _gitRepository.FullPath(".git/index.lock");
        await File.WriteAllTextAsync(lockFile, string.Empty, TestContext.Current.CancellationToken);

        var stage = _git.StageAsync(_gitRepository.Path, "file.txt");
        await Task.Delay(200, TestContext.Current.CancellationToken);
        File.Delete(lockFile);
        await stage;

        _gitRepository.RunGit(["diff", "--cached", "--name-only"]).Trim().Should().Be("file.txt");
    }

    [Fact]
    public async Task UnstageAsync_WithARename_LeavesNothingStaged()
    {
        _gitRepository.CommitFile("old.txt", "content");
        _gitRepository.RunGit(["mv", "old.txt", "new.txt"]);
        var rename = (await _git.GetStatusAsync(_gitRepository.Path, TestContext.Current.CancellationToken)).Changes.Single();

        await _git.UnstageAsync(_gitRepository.Path, [rename.Path, rename.OriginalPath!]);

        var status = await _git.GetStatusAsync(_gitRepository.Path, TestContext.Current.CancellationToken);
        status.Changes.Should().NotContain(change => change.IsStaged);
    }

    [Fact]
    public async Task RestoreAsync_WithStagedAndUnstagedChanges_KeepsTheStagedContent()
    {
        _gitRepository.CommitFile("file.txt", "committed");
        _gitRepository.WriteFile("file.txt", "staged");
        await _git.StageAsync(_gitRepository.Path, "file.txt");
        _gitRepository.WriteFile("file.txt", "unstaged");

        await _git.RestoreAsync(_gitRepository.Path, "file.txt");

        (await File.ReadAllTextAsync(_gitRepository.FullPath("file.txt"), TestContext.Current.CancellationToken)).Should().Be("staged");
    }

    [Fact]
    public async Task GetUnstagedDiffAsync_WithOutdatedFileTimes_LeavesTheIndexUnchanged()
    {
        _gitRepository.CommitFile("file.txt", "content\n");
        var index = _gitRepository.FullPath(".git/index");
        File.SetLastWriteTimeUtc(_gitRepository.FullPath("file.txt"), DateTime.UtcNow.AddMinutes(1));
        var indexBefore = await File.ReadAllBytesAsync(index, TestContext.Current.CancellationToken);

        await _git.GetUnstagedDiffAsync(_gitRepository.Path, "file.txt", TestContext.Current.CancellationToken);

        (await File.ReadAllBytesAsync(index, TestContext.Current.CancellationToken)).Should().Equal(indexBefore);
    }
}
