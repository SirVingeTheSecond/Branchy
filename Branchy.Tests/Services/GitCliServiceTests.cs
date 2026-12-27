using System.Diagnostics;
using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitCliServiceTests : IDisposable
{
    private readonly GitCliService _git = new();
    private readonly TemporaryGitRepository _gitRepository = new();
    private readonly List<TemporaryGitRepository> _remotes = [];

    public void Dispose()
    {
        _gitRepository.Dispose();
        _remotes.ForEach(remote => remote.Dispose());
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

        await GitOperation.Unstage(rename).Run(_git, await _git.GetLocationAsync(_gitRepository.Path), _ => { }, TestContext.Current.CancellationToken);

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
        var sleepIdFile = Path.Combine(_gitRepository.Path, "sleep-id.txt").Replace('\\', '/');
        using var remote = new TemporaryGitRepository(isBare: true);
        _gitRepository.RunGit(["remote", "add", "origin", remote.Path]);
        _gitRepository.RunGit(["config", "remote.origin.receivepack", $"sleep {RemoteWaitSeconds} & cat /proc/$!/winpid > '{sleepIdFile}'; wait; git-receive-pack"]);
        _gitRepository.CommitFile("file.txt", "content");
        using var cancelPush = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var stopwatch = Stopwatch.StartNew();
        var push = _git.PushAsync(_gitRepository.Path, _ => { }, cancelPush.Token);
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

        // Windows can still list a process for a moment after it was killed.
        while (Process.GetProcesses().Any(process => process.Id == sleepId))
        {
            stopwatch.Elapsed.Should().BeLessThan(allowedTime, "the sleep should be stopped");
            await Task.Delay(pollInterval, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task DeleteRemoteBranchAsync_WithATagOfTheSameName_DeletesOnlyTheBranch()
    {
        using var remote = new TemporaryGitRepository(isBare: true);
        _gitRepository.RunGit(["remote", "add", "origin", remote.Path]);
        _gitRepository.CommitFile("file.txt", "content");
        _gitRepository.RunGit(["tag", "topic"]);
        _gitRepository.RunGit(["push", "origin", "main", "main:topic", "refs/tags/topic"]);

        await _git.DeleteRemoteBranchAsync(_gitRepository.Path, "origin", "topic", _ => { }, TestContext.Current.CancellationToken);

        remote.RunGit(["for-each-ref", "--format=%(refname)"]).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Should().Equal("refs/heads/main", "refs/tags/topic");
    }

    [Fact]
    public async Task GetStashesAsync_WithStashes_ListsThemNewestFirst()
    {
        _gitRepository.CommitFile("file.txt", "content");
        _gitRepository.WriteFile("new.txt", "new");
        _gitRepository.RunGit(["stash", "push", "--include-untracked", "-m", "first | with a bar"]);
        _gitRepository.WriteFile("file.txt", "changed");
        _gitRepository.RunGit(["stash", "push"]);

        var stashes = await _git.GetStashesAsync(_gitRepository.Path, TestContext.Current.CancellationToken);

        stashes.Select(stash => (stash.Index, stash.Message)).Should().Equal(
            (0, "WIP on main: " + _gitRepository.RunGit(["log", "-1", "--format=%h %s"]).Trim()),
            (1, "On main: first | with a bar"));
        stashes[0].Id.Should().Be(_gitRepository.RunGit(["rev-parse", "stash@{0}"]).Trim());
    }

    [Fact]
    public async Task StashAsync_WithUntrackedFile_StashesItAndCleansTheTree()
    {
        _gitRepository.CommitFile("file.txt", "content");
        _gitRepository.WriteFile("file.txt", "changed");
        _gitRepository.WriteFile("new.txt", "new");

        await _git.StashAsync(_gitRepository.Path, new StashRequest("half done", IncludeUntracked: true));

        (await _git.GetStatusAsync(_gitRepository.Path, TestContext.Current.CancellationToken)).Changes.Should().BeEmpty();
        _gitRepository.RunGit(["stash", "list", "--format=%gs"]).Trim().Should().Be("On main: half done");
    }

    // Every operation below stops on a conflict.
    // A linked worktree starts on its own branch at the tip of main.
    [Theory]
    [InlineData("unborn", "main", OperationInProgress.None)]
    [InlineData("detached", null, OperationInProgress.None)]
    [InlineData("merge", "main", OperationInProgress.Merge, "other")]
    [InlineData("merge from pull", "main", OperationInProgress.Merge, "origin/main")]
    [InlineData("rebase", "main", OperationInProgress.Rebase)]
    [InlineData("rebase with the apply backend", "main", OperationInProgress.Rebase)]
    [InlineData("rebase that stops at a merge commit", "main", OperationInProgress.Rebase)]
    [InlineData("rebase of a detached HEAD", null, OperationInProgress.Rebase)]
    [InlineData("am", "main", OperationInProgress.None)]
    [InlineData("cherry-pick", "main", OperationInProgress.CherryPick)]
    [InlineData("cherry-pick with reftable", "main", OperationInProgress.CherryPick)]
    [InlineData("cherry-pick of two commits after the first is committed", "main", OperationInProgress.CherryPick)]
    [InlineData("revert", "main", OperationInProgress.Revert)]
    [InlineData("revert of two commits after the first is committed", "main", OperationInProgress.Revert)]
    [InlineData("linked worktree beside a merge in the main worktree", "linked", OperationInProgress.None)]
    [InlineData("merge in a linked worktree", "linked", OperationInProgress.Merge, "other")]
    public async Task GetHeadAsync_InEachOperationState_ReturnsItsBranchCommitAndOperation(
        string state,
        string? branchName,
        OperationInProgress operation,
        string? mergeSourceName = null)
    {
        var folder = ArrangeHeadState(state);

        var head = await _git.GetHeadAsync(await _git.GetLocationAsync(folder), TestContext.Current.CancellationToken);

        var commitId = state == "unborn" ? null : _gitRepository.RunGit(["-C", folder, "rev-parse", "HEAD"]).Trim();
        head.Should().Be(new RepositoryHead(branchName, commitId, operation, mergeSourceName));
    }

    // The branch remote-only exists only as the remote branch origin/remote-only.
    // The stash is a commit too but no branch.
    [Fact]
    public async Task ReadLogAsync_WithRefsOfEachKind_LabelsTheirCommits()
    {
        _gitRepository.CommitFile("tagged.txt", "content");
        _gitRepository.RunGit(["tag", "v1"]);
        _gitRepository.RunGit(["switch", "-c", "remote-only"]);
        _gitRepository.CommitFile("remote.txt", "content");
        _gitRepository.RunGit(["update-ref", "refs/remotes/origin/remote-only", "HEAD"]);
        _gitRepository.RunGit(["symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/remote-only"]);
        _gitRepository.RunGit(["switch", "main"]);
        _gitRepository.RunGit(["branch", "-D", "remote-only"]);
        _gitRepository.CommitFile("main.txt", "content");
        _gitRepository.WriteFile("main.txt", "changed");
        _gitRepository.RunGit(["stash"]);

        var attached = await ReadLabelsBySubjectAsync();
        _gitRepository.RunGit(["switch", "--detach", "v1"]);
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

    // A merge lists only what the merged branch brought against the first parent.
    [Theory]
    [InlineData("root commit", "A first.txt")]
    [InlineData("rename", "R renamed.txt first.txt")]
    [InlineData("merge", "A other.txt")]
    public async Task GetCommitFilesAsync_ForCommit_ListsItsFiles(string commitKind, string expectedFile)
    {
        _gitRepository.CommitFile("first.txt", "1\n2\n3\n4\n");
        switch (commitKind)
        {
            case "rename":
                _gitRepository.RunGit(["mv", "first.txt", "renamed.txt"]);
                _gitRepository.RunGit(["commit", "-m", "Renaming"]);
                break;
            case "merge":
                _gitRepository.RunGit(["switch", "-c", "other"]);
                _gitRepository.CommitFile("other.txt", "content");
                _gitRepository.RunGit(["switch", "main"]);
                _gitRepository.CommitFile("main.txt", "content");
                _gitRepository.RunGit(["merge", "--no-ff", "-m", "Merging", "other"]);
                break;
        }

        var head = (await ReadLogAsync())[0];
        var files = await _git.GetCommitFilesAsync(await _git.GetLocationAsync(_gitRepository.Path), head.Comparison, TestContext.Current.CancellationToken);

        var kindLetters = new Dictionary<FileChangeKind, string> { [FileChangeKind.Added] = "A", [FileChangeKind.Renamed] = "R" };
        files.Select(file => $"{kindLetters[file.Kind]} {file.Path} {file.OriginalPath}".Trim()).Should().Equal(expectedFile);
    }

    [Fact]
    public async Task FileComparisons_ForStashWithUntrackedFiles_ListTrackedAndUntrackedFiles()
    {
        _gitRepository.CommitFile("file.txt", "content");
        _gitRepository.WriteFile("file.txt", "changed");
        _gitRepository.WriteFile("new.txt", "new");
        _gitRepository.RunGit(["stash", "push", "--include-untracked"]);
        var location = await _git.GetLocationAsync(_gitRepository.Path);
        var stash = (await _git.GetStashesAsync(_gitRepository.Path, TestContext.Current.CancellationToken))[0];

        var files = new List<CommitFileChange>();
        foreach (var comparison in stash.FileComparisons)
        {
            files.AddRange(await _git.GetCommitFilesAsync(location, comparison, TestContext.Current.CancellationToken));
        }

        files.Select(file => (file.Kind, file.Path)).Should().Equal((FileChangeKind.Modified, "file.txt"), (FileChangeKind.Added, "new.txt"));
    }

    private async Task<List<Commit>> ReadLogAsync()
    {
        var commits = new List<Commit>();
        var head = _gitRepository.RunGit(["rev-parse", "HEAD"]).Trim();
        await _git.ReadLogAsync(_gitRepository.Path, head, commits.Add, TestContext.Current.CancellationToken);
        return commits;
    }

    private async Task<Dictionary<string, IReadOnlyList<CommitLabel>>> ReadLabelsBySubjectAsync() =>
        (await ReadLogAsync()).ToDictionary(commit => commit.Subject, commit => commit.Labels);

    // Returns the folder of the worktree to read.
    private string ArrangeHeadState(string state)
    {
        if (state == "unborn")
        {
            return _gitRepository.Path;
        }

        _gitRepository.CommitConflictingBranches();
        switch (state)
        {
            case "detached":
                _gitRepository.RunGit(["switch", "--detach"]);
                return _gitRepository.Path;
            case "merge" or "rebase" or "cherry-pick":
                _gitRepository.StopOnConflict(_gitRepository.Path, state, "other");
                return _gitRepository.Path;
            case "merge from pull":
                ArrangePullOfOtherAsOriginMain();
                _gitRepository.StopOnConflict(_gitRepository.Path, "pull", "--no-rebase");
                return _gitRepository.Path;
            case "rebase with the apply backend":
                _gitRepository.StopOnConflict(_gitRepository.Path, "rebase", "--apply", "other");
                return _gitRepository.Path;
            case "rebase that stops at a merge commit":
                _gitRepository.StopOnConflict(_gitRepository.Path, "merge", "other");
                _gitRepository.CommitFile("file.txt", "resolved");
                _gitRepository.StopOnConflict(_gitRepository.Path, "rebase", "--rebase-merges", "--no-ff", "HEAD~2");
                return _gitRepository.Path;
            case "am":
                _gitRepository.WriteFile("other.patch", _gitRepository.RunGit(["format-patch", "-1", "--stdout", "other"]));
                _gitRepository.StopOnConflict(_gitRepository.Path, "am", "other.patch");
                return _gitRepository.Path;
            case "rebase of a detached HEAD":
                _gitRepository.RunGit(["switch", "--detach"]);
                _gitRepository.StopOnConflict(_gitRepository.Path, "rebase", "other");
                return _gitRepository.Path;
            case "cherry-pick with reftable":
                _gitRepository.RunGit(["refs", "migrate", "--ref-format=reftable"]);
                _gitRepository.StopOnConflict(_gitRepository.Path, "cherry-pick", "other");
                return _gitRepository.Path;
            case "cherry-pick of two commits after the first is committed":
                _gitRepository.RunGit(["switch", "-c", "second", "other"]);
                _gitRepository.CommitFile("second.txt", "second");
                _gitRepository.RunGit(["switch", "main"]);
                _gitRepository.StopOnConflict(_gitRepository.Path, "cherry-pick", "other", "second");
                _gitRepository.CommitFile("file.txt", "resolved");
                return _gitRepository.Path;
            case "revert":
                _gitRepository.StopOnConflict(_gitRepository.Path, "revert", "--no-edit", "HEAD~1");
                return _gitRepository.Path;
            case "revert of two commits after the first is committed":
                _gitRepository.CommitFile("file.txt", "second");
                _gitRepository.StopOnConflict(_gitRepository.Path, "revert", "--no-edit", "HEAD~1", "HEAD");
                _gitRepository.CommitFile("file.txt", "resolved");
                return _gitRepository.Path;
            case "linked worktree beside a merge in the main worktree":
                var linked = AddLinkedWorktreeOnBranchLinked();
                _gitRepository.StopOnConflict(_gitRepository.Path, "merge", "other");
                return linked;
            case "merge in a linked worktree":
                var linkedWithMerge = AddLinkedWorktreeOnBranchLinked();
                _gitRepository.StopOnConflict(linkedWithMerge, "merge", "other");
                return linkedWithMerge;
            default:
                throw new ArgumentOutOfRangeException(nameof(state), state, "No arrangement for this state.");
        }
    }

    private void ArrangePullOfOtherAsOriginMain()
    {
        var remote = new TemporaryGitRepository(isBare: true);
        _remotes.Add(remote);
        _gitRepository.MoveOtherToOriginMain(remote);
    }

    private string AddLinkedWorktreeOnBranchLinked()
    {
        var linked = _gitRepository.AddLinkedWorktree();
        _gitRepository.RunGit(["-C", linked, "branch", "-m", "linked"]);
        return linked;
    }
}
