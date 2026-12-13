using System.Diagnostics;
using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

/// <summary>
/// Runs the real git executable against temporary repositories.
/// These tests check that each command passes the options its behavior depends on.
/// </summary>
public sealed class GitCliServiceTests : IDisposable
{
    private readonly GitCliService _git = new();
    private readonly TempGitRepository _repository = new();
    private readonly List<TempGitRepository> _remotes = [];

    public void Dispose()
    {
        _repository.Dispose();
        _remotes.ForEach(remote => remote.Dispose());
    }

    [Fact]
    public async Task GetFoldersAsync_InASubfolderOfALinkedWorktree_ReturnsItsRootItsGitFolderAndTheSharedOne()
    {
        _repository.CommitFile("file.txt", "content");
        var linked = _repository.AddLinkedWorktree();
        var subfolder = Directory.CreateDirectory(Path.Combine(linked, "src")).FullName;

        var folders = await _git.GetFoldersAsync(subfolder);

        var commonGitFolder = Path.GetFullPath(_repository.FullPath(".git"));
        folders.Should().Be(new RepositoryFolders(
            Path.GetFullPath(linked),
            Path.Combine(commonGitFolder, "worktrees", Path.GetFileName(linked)),
            commonGitFolder));
    }

    [Fact]
    public async Task GetStatusAsync_WithAnUntrackedFileInAnUntrackedFolder_ListsTheFile()
    {
        _repository.WriteFile("new folder/new file.txt", "content");

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);

        status.Changes.Should().Equal(new FileChange("new folder/new file.txt", FileChangeKind.Untracked, IsStaged: false));
    }

    [Fact]
    public async Task CommandLogged_AfterAWriteAReadAndAnIndexRefresh_HasOnlyTheWriteWithItsExitCode()
    {
        _repository.WriteFile("file.txt", "content");
        var logged = new List<GitCommandRecord>();
        _git.CommandLogged += logged.Add;

        await _git.StageAsync(_repository.Path, "file.txt");
        await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);
        await _git.RefreshIndexAsync(_repository.Path);

        logged.Should().ContainSingle().Which.Should().Match<GitCommandRecord>(record =>
            record.CommandLine == "git add -- file.txt" && record.ExitCode == GitRunner.SuccessExitCode);
    }

    [Fact]
    public async Task CommandLogged_AfterAFailedWrite_HasItsExitCodeAndGitsError()
    {
        _repository.CommitFile("file.txt", "content");
        var logged = new List<GitCommandRecord>();
        _git.CommandLogged += logged.Add;

        var switchToMissingBranch = () => _git.SwitchAsync(_repository.Path, "missing");

        await switchToMissingBranch.Should().ThrowAsync<GitException>();
        logged.Should().ContainSingle().Which.Should().Match<GitCommandRecord>(record =>
            record.ExitCode != GitRunner.SuccessExitCode && record.Output.Contains("missing"));
    }

    [Theory]
    [InlineData("Writing objects:  50%\rWriting objects: 100%, done.\n", "Writing objects: 100%, done.\n")]
    [InlineData("first\r\nsecond", "first\nsecond")]
    public void LastStateOfEachLine_WithProgressAndLineEnds_KeepsTheLastStateOfEachLine(string output, string expected) =>
        GitRunner.LastStateOfEachLine(output).Should().Be(expected);

    [Fact]
    public async Task StageAsync_WithAPatternCharacterInThePath_StagesOnlyThatFile()
    {
        _repository.WriteFile("[ab].txt", "content");
        _repository.WriteFile("a.txt", "content");

        await _git.StageAsync(_repository.Path, "[ab].txt");

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);
        status.Changes.Where(change => change.IsStaged).Select(change => change.Path).Should().Equal("[ab].txt");
    }

    [Fact]
    public async Task StageAsync_WhileAnotherProcessBrieflyHoldsTheIndexLock_StagesAfterTheLockIsGone()
    {
        _repository.CommitFile("file.txt", "before");
        _repository.WriteFile("file.txt", "after");
        var lockFile = _repository.FullPath(".git/index.lock");
        await File.WriteAllTextAsync(lockFile, string.Empty, TestContext.Current.CancellationToken);

        var stage = _git.StageAsync(_repository.Path, "file.txt");
        await Task.Delay(200, TestContext.Current.CancellationToken);
        File.Delete(lockFile);
        await stage;

        _repository.RunGit(["diff", "--cached", "--name-only"]).Trim().Should().Be("file.txt");
    }

    [Fact]
    public async Task UnstageAsync_BeforeTheFirstCommit_UnstagesTheFile()
    {
        _repository.WriteFile("file.txt", "content");
        await _git.StageAsync(_repository.Path, "file.txt");

        await _git.UnstageAsync(_repository.Path, ["file.txt"]);

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);
        status.Changes.Should().Equal(new FileChange("file.txt", FileChangeKind.Untracked, IsStaged: false));
    }

    [Fact]
    public async Task Unstage_WithARename_LeavesNothingStaged()
    {
        _repository.CommitFile("old.txt", "content");
        _repository.RunGit(["mv", "old.txt", "new.txt"]);
        var rename = (await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken)).Changes.Single();

        await GitOperation.Unstage(rename).Run(_git, _repository.Path, _ => { }, TestContext.Current.CancellationToken);

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);
        status.Changes.Should().NotContain(change => change.IsStaged);
    }

    [Fact]
    public async Task UnstageAsync_WithMorePathsThanFitOnACommandLine_UnstagesAll()
    {
        var paths = Enumerable.Range(0, 2_000).Select(number => $"some-folder/file-{number:0000}.txt").ToList();
        foreach (var path in paths)
        {
            _repository.WriteFile(path, "content");
        }

        _repository.RunGit(["add", "--all"]);

        await _git.UnstageAsync(_repository.Path, paths);

        _repository.RunGit(["diff", "--cached", "--name-only"]).Should().BeEmpty();
    }

    [Fact]
    public async Task CommitAsync_WithANonAsciiMessage_StoresTheMessageUnchanged()
    {
        const string message = "Adding caf\u00e9 and bl\u00e5b\u00e6r";
        _repository.WriteFile("file.txt", "content");
        await _git.StageAsync(_repository.Path, "file.txt");

        await _git.CommitAsync(_repository.Path, message);

        _repository.RunGit(["log", "-1", "--format=%s"]).Trim().Should().Be(message);
    }

    [Fact]
    public async Task RestoreAsync_WithStagedAndUnstagedChanges_KeepsTheStagedContent()
    {
        _repository.CommitFile("file.txt", "committed");
        _repository.WriteFile("file.txt", "staged");
        await _git.StageAsync(_repository.Path, "file.txt");
        _repository.WriteFile("file.txt", "unstaged");

        await _git.RestoreAsync(_repository.Path, "file.txt");

        (await File.ReadAllTextAsync(_repository.FullPath("file.txt"), TestContext.Current.CancellationToken)).Should().Be("staged");
    }

    [Fact]
    public async Task PushAsync_WithABranchWithoutUpstream_PushesAndSetsTheUpstream()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");

        await _git.PushAsync(_repository.Path, _ => { }, TestContext.Current.CancellationToken);

        Upstream().Should().Be("origin/main");
    }

    [Fact]
    public async Task PushAsync_WithObjectsToSend_ReportsWritingThemToTheEnd()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        var steps = new List<GitProgress>();

        await _git.PushAsync(_repository.Path, steps.Add, TestContext.Current.CancellationToken);

        steps.Should().Contain(new GitProgress("Writing objects", 100));
    }

    // The receive-pack command of the remote starts a sleep that waits far longer than the test allows.
    // It writes the Windows process id of the sleep to a file before it waits.
    // The push is cancelled once the file exists, while the sleep certainly runs.
    // Git for Windows' shell starts the sleep outside the process tree that Process.Kill finds.
    [Fact]
    public async Task PushAsync_CancelledWhileTheRemoteDoesNotAnswer_StopsGitAndEveryProcessItStarted()
    {
        const int RemoteWaitSeconds = 60;
        var allowedTime = TimeSpan.FromSeconds(RemoteWaitSeconds / 2);
        var pollInterval = TimeSpan.FromMilliseconds(50);
        var sleepIdFile = Path.Combine(_repository.Path, "sleep-id.txt").Replace('\\', '/');
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.RunGit(["config", "remote.origin.receivepack", $"sleep {RemoteWaitSeconds} & cat /proc/$!/winpid > '{sleepIdFile}'; wait; git-receive-pack"]);
        _repository.CommitFile("file.txt", "content");
        using var cancelPush = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var stopwatch = Stopwatch.StartNew();
        var push = _git.PushAsync(_repository.Path, _ => { }, cancelPush.Token);
        while (!File.Exists(sleepIdFile) || new FileInfo(sleepIdFile).Length == 0)
        {
            stopwatch.Elapsed.Should().BeLessThan(allowedTime, "the remote should start its sleep");
            await Task.Delay(pollInterval, TestContext.Current.CancellationToken);
        }

        await cancelPush.CancelAsync();

        var awaitPush = () => push;
        await awaitPush.Should().ThrowAsync<OperationCanceledException>();
        stopwatch.Elapsed.Should().BeLessThan(allowedTime);
        var sleepId = int.Parse(File.ReadAllText(sleepIdFile));
        Process.GetProcesses().Should().NotContain(process => process.Id == sleepId);
    }

    [Fact]
    public async Task FetchAsync_WithABranchDeletedOnTheRemote_RemovesItsRemoteBranch()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["push", "origin", "main", "main:gone"]);
        remote.RunGit(["branch", "-D", "gone"]);

        await _git.FetchAsync(_repository.Path, _ => { }, TestContext.Current.CancellationToken);

        var branches = await _git.GetBranchesAsync(_repository.Path, TestContext.Current.CancellationToken);
        branches.Select(branch => branch.Name).Should().Equal("main", "origin/main");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateBranch_FromARemoteBranch_HasNoUpstream(bool switchesToIt)
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["push", "origin", "main"]);

        var create = switchesToIt ? _git.SwitchToNewBranchAsync : (Func<string, string, string, Task>)_git.CreateBranchAsync;
        await create(_repository.Path, "topic", "refs/remotes/origin/main");

        var upstream = () => _repository.RunGit(["rev-parse", "--abbrev-ref", "topic@{upstream}"]);
        upstream.Should().Throw<InvalidOperationException>().WithMessage("*no upstream*");
    }

    [Fact]
    public async Task RenameBranchAsync_OfTheCurrentBranch_KeepsHeadAndUpstream()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["push", "--set-upstream", "origin", "main"]);

        await _git.RenameBranchAsync(_repository.Path, "main", "trunk");

        _repository.RunGit(["symbolic-ref", "HEAD"]).Trim().Should().Be("refs/heads/trunk");
        _repository.RunGit(["rev-parse", "--abbrev-ref", "trunk@{upstream}"]).Trim().Should().Be("origin/main");
    }

    [Fact]
    public async Task DeleteRemoteBranchAsync_WithATagOfTheSameName_DeletesOnlyTheBranch()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["tag", "topic"]);
        _repository.RunGit(["push", "origin", "main", "main:topic", "refs/tags/topic"]);

        await _git.DeleteRemoteBranchAsync(_repository.Path, "origin", "topic", _ => { }, TestContext.Current.CancellationToken);

        remote.RunGit(["for-each-ref", "--format=%(refname)"]).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Should().Equal("refs/heads/main", "refs/tags/topic");
    }

    [Fact]
    public async Task DeleteRemoteBranchAsync_OfABranchTheRemoteNoLongerHas_RemovesItsRemoteBranch()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["push", "origin", "main", "main:gone"]);
        remote.RunGit(["branch", "-D", "gone"]);

        await _git.DeleteRemoteBranchAsync(_repository.Path, "origin", "gone", _ => { }, TestContext.Current.CancellationToken);

        var branches = await _git.GetBranchesAsync(_repository.Path, TestContext.Current.CancellationToken);
        branches.Select(branch => branch.Name).Should().Equal("main", "origin/main");
    }

    [Fact]
    public async Task PullAsync_WithADivergedBranch_MergesWithoutAskingForAMessage()
    {
        using var remote = new TempGitRepository(isBare: true);
        _repository.RunGit(["remote", "add", "origin", remote.Path]);
        _repository.CommitFile("file.txt", "content");
        await _git.PushAsync(_repository.Path, _ => { }, TestContext.Current.CancellationToken);
        using var otherClone = new TempGitRepository();
        otherClone.RunGit(["pull", remote.Path, "main"]);
        otherClone.CommitFile("theirs.txt", "content");
        otherClone.RunGit(["push", remote.Path, "HEAD:main"]);
        _repository.CommitFile("ours.txt", "content");

        await _git.PullAsync(_repository.Path, _ => { }, TestContext.Current.CancellationToken);

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);
        status.Upstream.Should().Be(new UpstreamCounts(AheadBy: 2, BehindBy: 0));
    }

    [Fact]
    public async Task GetUnstagedDiffAsync_WithNoPrefixConfigured_KeepsTheStandardPrefixes()
    {
        _repository.CommitFile("file.txt", "before\n");
        _repository.RunGit(["config", "diff.noprefix", "true"]);
        _repository.WriteFile("file.txt", "after\n");

        var diff = await _git.GetUnstagedDiffAsync(_repository.Path, "file.txt", TestContext.Current.CancellationToken);

        diff.Text.Split('\n').Should().Contain(["--- a/file.txt", "+++ b/file.txt"]);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("diff")]
    public async Task Read_WithOutdatedFileTimes_LeavesTheIndexUnchanged(string read)
    {
        _repository.CommitFile("file.txt", "content\n");
        File.SetLastWriteTimeUtc(_repository.FullPath("file.txt"), DateTime.UtcNow.AddHours(-1));
        var index = _repository.FullPath(".git/index");
        var indexBefore = await File.ReadAllBytesAsync(index, TestContext.Current.CancellationToken);

        Func<Task> runRead = read == "status"
            ? () => _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken)
            : () => _git.GetUnstagedDiffAsync(_repository.Path, "file.txt", TestContext.Current.CancellationToken);

        await runRead();

        (await File.ReadAllBytesAsync(index, TestContext.Current.CancellationToken)).Should().Equal(indexBefore);
    }

    [Fact]
    public async Task GetStagedDiffAsync_BeforeTheFirstCommit_ShowsTheStagedFileAsAdded()
    {
        _repository.WriteFile("file.txt", "content\n");
        _repository.RunGit(["add", "file.txt"]);

        var diff = await _git.GetStagedDiffAsync(_repository.Path, "file.txt", TestContext.Current.CancellationToken);

        diff.Text.Split('\n').Should().Contain(["+++ b/file.txt", "+content"]);
    }

    [Fact]
    public async Task GetBranchesAsync_WithADetachedHead_ListsOnlyRealBranchesAndNoneCurrent()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["checkout", "--detach"]);

        var branches = await _git.GetBranchesAsync(_repository.Path, TestContext.Current.CancellationToken);

        var commitId = _repository.RunGit(["rev-parse", "HEAD"]).Trim();
        branches.Should().Equal(new Branch("main", "main", IsCurrent: false, IsRemote: false, "refs/heads/main", RemoteName: null, commitId));
    }

    [Fact]
    public async Task GetBranchesAsync_WithATagOfTheSameName_ReturnsTheLocalNameWithoutThePrefix()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.RunGit(["tag", "main"]);

        var branches = await _git.GetBranchesAsync(_repository.Path, TestContext.Current.CancellationToken);

        branches.Should().ContainSingle().Which.LocalName.Should().Be("main");
    }

    // A stash with untracked files has a third parent.
    [Fact]
    public async Task GetStashesAsync_WithStashes_ListsThemNewestFirst()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.WriteFile("new.txt", "new");
        _repository.RunGit(["stash", "push", "--include-untracked", "-m", "first | with a bar"]);
        _repository.WriteFile("file.txt", "changed");
        _repository.RunGit(["stash", "push"]);

        var stashes = await _git.GetStashesAsync(_repository.Path, TestContext.Current.CancellationToken);

        stashes.Select(stash => (stash.Index, stash.Message, stash.ParentIds.Count)).Should().Equal(
            (0, "WIP on main: " + _repository.RunGit(["log", "-1", "--format=%h %s"]).Trim(), 2),
            (1, "On main: first | with a bar", 3));
        stashes[0].Id.Should().Be(_repository.RunGit(["rev-parse", "stash@{0}"]).Trim());
    }

    [Fact]
    public async Task StashAsync_WithUntrackedFile_StashesItAndCleansTheTree()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.WriteFile("file.txt", "changed");
        _repository.WriteFile("new.txt", "new");

        await _git.StashAsync(_repository.Path, new StashRequest("half done", IncludeUntracked: true));

        (await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken)).Changes.Should().BeEmpty();
        _repository.RunGit(["stash", "list", "--format=%gs"]).Trim().Should().Be("On main: half done");
    }

    [Fact]
    public async Task PopStashAsync_WithAStagedChangeInTheStash_RestoresItUnstaged()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.WriteFile("file.txt", "changed");
        _repository.RunGit(["add", "file.txt"]);
        _repository.RunGit(["stash"]);

        await _git.PopStashAsync(_repository.Path, 0);

        (await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken)).Changes.Should().Equal(
            new FileChange("file.txt", FileChangeKind.Modified, IsStaged: false));
    }

    // Git writes the reason without a "fatal:" prefix.
    [Fact]
    public async Task StashAsync_OnUnbornBranch_ShowsGitsReason()
    {
        _repository.RunGit(["config", "core.autocrlf", "false"]);
        _repository.WriteFile("file.txt", "content");
        _repository.RunGit(["add", "file.txt"]);

        var stash = () => _git.StashAsync(_repository.Path, new StashRequest(string.Empty, IncludeUntracked: true));

        (await stash.Should().ThrowAsync<GitException>()).Which.Message.Should().Contain("initial commit");
    }

    [Fact]
    public async Task GetVersionAsync_WithTheGitOnThePath_ReturnsAtLeastTheMinimum()
    {
        var version = await _git.GetVersionAsync();

        version.Should().BeGreaterThanOrEqualTo(Repository.MinimumGitVersion);
    }

    [Theory]
    [InlineData("remote.origin.promisor", "true", true)]
    [InlineData("remote.origin.url", "C:/remote", false)]
    public async Task IsPartialCloneAsync_WithARemoteSetting_IsTrueOnlyForAPromisor(string key, string value, bool isPartialClone)
    {
        _repository.RunGit(["config", key, value]);

        (await _git.IsPartialCloneAsync(_repository.Path)).Should().Be(isPartialClone);
    }

    // A diverged branch always needs a merge commit.
    // A branch ahead of main fast-forwards unless merge.ff is false.
    [Theory]
    [InlineData("diverged")]
    [InlineData("ahead with merge.ff false")]
    public async Task MergeAsync_ThatNeedsAMergeCommit_CommitsGitsMessage(string arrangement)
    {
        _repository.CommitFile("file.txt", "base");
        _repository.RunGit(["switch", "--quiet", "-c", "feature"]);
        _repository.CommitFile("feature.txt", "feature");
        _repository.RunGit(["switch", "--quiet", "main"]);
        if (arrangement == "diverged")
        {
            _repository.CommitFile("main.txt", "main");
        }
        else
        {
            _repository.RunGit(["config", "merge.ff", "false"]);
        }

        await _git.MergeAsync(_repository.Path, "feature");

        _repository.RunGit(["log", "-1", "--format=%s"]).Trim().Should().Be("Merge branch 'feature'");
        _repository.RunGit(["log", "-1", "--format=%p"]).Trim().Split(' ').Should().HaveCount(2);
    }

    // Every operation below stops on a conflict.
    // A linked worktree starts on its own branch at the tip of main.
    [Theory]
    [InlineData("unborn", "main", OperationInProgress.None)]
    [InlineData("detached", null, OperationInProgress.None)]
    [InlineData("merge", "main", OperationInProgress.Merge, "other")]
    [InlineData("merge from pull", "main", OperationInProgress.Merge, "origin/main")]
    [InlineData("rebase", "main", OperationInProgress.Rebase)]
    [InlineData("rebase of a detached HEAD", null, OperationInProgress.Rebase)]
    [InlineData("cherry-pick", "main", OperationInProgress.CherryPick)]
    [InlineData("cherry-pick with reftable", "main", OperationInProgress.CherryPick)]
    [InlineData("cherry-pick of two commits after the first is committed", "main", OperationInProgress.CherryPick)]
    [InlineData("revert", "main", OperationInProgress.Revert)]
    [InlineData("linked worktree beside a merge in the main worktree", "linked", OperationInProgress.None)]
    [InlineData("merge in a linked worktree", "linked", OperationInProgress.Merge, "other")]
    public async Task GetHeadAsync_InAState_ReturnsItsBranchCommitAndOperation(
        string state,
        string? branchName,
        OperationInProgress operation,
        string? mergeSourceName = null)
    {
        var folder = ArrangeHeadState(state);

        var head = await _git.GetHeadAsync(await _git.GetFoldersAsync(folder), TestContext.Current.CancellationToken);

        var commitId = state == "unborn" ? null : _repository.RunGit(["-C", folder, "rev-parse", "HEAD"]).Trim();
        head.Should().Be(new RepositoryHead(branchName, commitId, operation, mergeSourceName));
    }

    // The branch remote-only exists only as the remote branch origin/remote-only.
    // The stash is a commit too but no branch.
    [Fact]
    public async Task ReadLogAsync_WithRefsOfEachKind_LabelsTheirCommits()
    {
        _repository.CommitFile("tagged.txt", "content");
        _repository.RunGit(["tag", "v1"]);
        _repository.RunGit(["switch", "-c", "remote-only"]);
        _repository.CommitFile("remote.txt", "content");
        _repository.RunGit(["update-ref", "refs/remotes/origin/remote-only", "HEAD"]);
        _repository.RunGit(["symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/remote-only"]);
        _repository.RunGit(["switch", "main"]);
        _repository.RunGit(["branch", "-D", "remote-only"]);
        _repository.CommitFile("main.txt", "content");
        _repository.WriteFile("main.txt", "changed");
        _repository.RunGit(["stash"]);

        var attached = await ReadLabelsBySubjectAsync();
        _repository.RunGit(["switch", "--detach", "v1"]);
        var detached = await ReadLabelsBySubjectAsync();

        attached.Should().BeEquivalentTo(new Dictionary<string, CommitLabel[]>
        {
            ["Adding main.txt"] = [new("main", CommitLabelKind.LocalBranch, IsHead: true)],
            ["Adding remote.txt"] = [new("origin/remote-only", CommitLabelKind.RemoteBranch, IsHead: false)],
            ["Adding tagged.txt"] = [new("v1", CommitLabelKind.Tag, IsHead: false)]
        });
        detached["Adding tagged.txt"].Should().Equal(
            new CommitLabel("HEAD", CommitLabelKind.DetachedHead, IsHead: true),
            new CommitLabel("v1", CommitLabelKind.Tag, IsHead: false));
    }

    // The commits get their dates from raw commit objects.
    // The branch commit is older than the base commit it forked from.
    // Git's default order by date would list the base before the branch commit.
    [Fact]
    public async Task ReadLogAsync_WithAMergeOfABranchOlderThanItsBase_ListsEveryCommitAfterItsChildren()
    {
        var root = WriteCommit("root", time: 5);
        var main = WriteCommit("main", time: 10, root);
        var branch = WriteCommit("branch", time: 1, root);
        var merge = WriteCommit("merge", time: 20, main, branch);
        _repository.RunGit(["update-ref", "refs/heads/main", merge]);

        var commits = await ReadLogAsync();

        var rowOf = commits.Select((commit, row) => (commit.Id, row)).ToDictionary();
        commits.Should().HaveCount(4).And.OnlyContain(commit => commit.ParentIds.All(parent => rowOf[parent] > rowOf[commit.Id]));
    }

    // Git accepts "--depth" only from a URL.
    [Fact]
    public async Task ReadLogAsync_InShallowClone_EndsAtTheBoundary()
    {
        _repository.CommitFile("first.txt", "content");
        _repository.CommitFile("second.txt", "content");
        _repository.CommitFile("third.txt", "content");
        using var clone = new TempGitRepository();
        clone.RunGit(["fetch", "--depth", "2", new Uri(_repository.Path).AbsoluteUri, "main:shallow"]);

        var commits = new List<Commit>();
        await _git.ReadLogAsync(clone.Path, headCommitId: null, commits.Add, TestContext.Current.CancellationToken);

        commits.Select(commit => commit.Subject).Should().Equal("Adding third.txt", "Adding second.txt");
        commits[^1].ParentIds.Should().BeEmpty();
    }

    // A merge lists only what the merged branch brought against the first parent.
    [Theory]
    [InlineData("root commit", "A first.txt")]
    [InlineData("rename", "R renamed.txt first.txt")]
    [InlineData("merge", "A other.txt")]
    public async Task GetCommitFilesAsync_ForCommit_ListsItsFiles(string commitKind, string expectedFile)
    {
        _repository.CommitFile("first.txt", "1\n2\n3\n4\n");
        switch (commitKind)
        {
            case "rename":
                _repository.RunGit(["mv", "first.txt", "renamed.txt"]);
                _repository.RunGit(["commit", "-m", "Renaming"]);
                break;
            case "merge":
                _repository.RunGit(["switch", "-c", "other"]);
                _repository.CommitFile("other.txt", "content");
                _repository.RunGit(["switch", "main"]);
                _repository.CommitFile("main.txt", "content");
                _repository.RunGit(["merge", "--no-ff", "-m", "Merging", "other"]);
                break;
        }

        var head = (await ReadLogAsync())[0];
        var files = await _git.GetCommitFilesAsync(_repository.Path, head, TestContext.Current.CancellationToken);

        var kindLetters = new Dictionary<FileChangeKind, string> { [FileChangeKind.Added] = "A", [FileChangeKind.Renamed] = "R" };
        files.Select(file => $"{kindLetters[file.Kind]} {file.Path} {file.OriginalPath}".Trim()).Should().Equal(expectedFile);
    }

    private async Task<List<Commit>> ReadLogAsync()
    {
        var commits = new List<Commit>();
        var head = _repository.RunGit(["rev-parse", "HEAD"]).Trim();
        await _git.ReadLogAsync(_repository.Path, head, commits.Add, TestContext.Current.CancellationToken);
        return commits;
    }

    private async Task<Dictionary<string, IReadOnlyList<CommitLabel>>> ReadLabelsBySubjectAsync() =>
        (await ReadLogAsync()).ToDictionary(commit => commit.Subject, commit => commit.Labels);

    // Writes a commit of the empty tree with the time as its author and committer date.
    private string WriteCommit(string subject, long time, params string[] parents)
    {
        var emptyTree = _repository.RunGit(["write-tree"]).Trim();
        var person = $"Branchy Test <test@branchy.local> {time} +0000";
        var lines = parents.Select(parent => $"parent {parent}").Prepend($"tree {emptyTree}").Append($"author {person}").Append($"committer {person}");
        var file = _repository.FullPath($"{subject}.commit");
        File.WriteAllText(file, string.Join('\n', lines) + $"\n\n{subject}\n");
        return _repository.RunGit(["hash-object", "-t", "commit", "-w", file]).Trim();
    }

    private string Upstream() => _repository.RunGit(["rev-parse", "--abbrev-ref", "@{upstream}"]).Trim();

    // Returns the folder of the worktree to read.
    private string ArrangeHeadState(string state)
    {
        if (state == "unborn")
        {
            return _repository.Path;
        }

        _repository.CommitConflictingBranches();
        switch (state)
        {
            case "detached":
                _repository.RunGit(["switch", "--detach"]);
                return _repository.Path;
            case "merge" or "rebase" or "cherry-pick":
                _repository.StopOnConflict(_repository.Path, state, "other");
                return _repository.Path;
            case "merge from pull":
                ArrangePullOfOtherAsOriginMain();
                _repository.StopOnConflict(_repository.Path, "pull", "--no-rebase");
                return _repository.Path;
            case "rebase of a detached HEAD":
                _repository.RunGit(["switch", "--detach"]);
                _repository.StopOnConflict(_repository.Path, "rebase", "other");
                return _repository.Path;
            case "cherry-pick with reftable":
                _repository.RunGit(["refs", "migrate", "--ref-format=reftable"]);
                _repository.StopOnConflict(_repository.Path, "cherry-pick", "other");
                return _repository.Path;
            case "cherry-pick of two commits after the first is committed":
                _repository.RunGit(["switch", "-c", "second", "other"]);
                _repository.CommitFile("second.txt", "second");
                _repository.RunGit(["switch", "main"]);
                _repository.StopOnConflict(_repository.Path, "cherry-pick", "other", "second");
                _repository.CommitFile("file.txt", "resolved");
                return _repository.Path;
            case "revert":
                _repository.StopOnConflict(_repository.Path, "revert", "--no-edit", "HEAD~1");
                return _repository.Path;
            case "linked worktree beside a merge in the main worktree":
                var linked = AddLinkedWorktreeOnBranchLinked();
                _repository.StopOnConflict(_repository.Path, "merge", "other");
                return linked;
            case "merge in a linked worktree":
                var linkedWithMerge = AddLinkedWorktreeOnBranchLinked();
                _repository.StopOnConflict(linkedWithMerge, "merge", "other");
                return linkedWithMerge;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "No arrangement for this state.");
        }
    }

    private void ArrangePullOfOtherAsOriginMain()
    {
        var remote = new TempGitRepository(isBare: true);
        _remotes.Add(remote);
        _repository.MoveOtherToOriginMain(remote);
    }

    private string AddLinkedWorktreeOnBranchLinked()
    {
        var linked = _repository.AddLinkedWorktree();
        _repository.RunGit(["-C", linked, "branch", "-m", "linked"]);
        return linked;
    }
}
