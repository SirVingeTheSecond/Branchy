using System.Diagnostics;
using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public class GitCliServiceTests : IDisposable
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
    public async Task Unstage_WithARename_LeavesNothingStaged()
    {
        _repository.CommitFile("old.txt", "content");
        _repository.RunGit(["mv", "old.txt", "new.txt"]);
        var rename = (await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken)).Changes.Single();

        await GitOperation.Unstage(rename).Run(_git, await _git.GetLocationAsync(_repository.Path), _ => { }, TestContext.Current.CancellationToken);

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);
        status.Changes.Should().NotContain(change => change.IsStaged);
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
    public async Task GetStashesAsync_WithStashes_ListsThemNewestFirst()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.WriteFile("new.txt", "new");
        _repository.RunGit(["stash", "push", "--include-untracked", "-m", "first | with a bar"]);
        _repository.WriteFile("file.txt", "changed");
        _repository.RunGit(["stash", "push"]);

        var stashes = await _git.GetStashesAsync(_repository.Path, TestContext.Current.CancellationToken);

        stashes.Select(stash => (stash.Index, stash.Message)).Should().Equal(
            (0, "WIP on main: " + _repository.RunGit(["log", "-1", "--format=%h %s"]).Trim()),
            (1, "On main: first | with a bar"));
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

        var head = await _git.GetHeadAsync(await _git.GetLocationAsync(folder), TestContext.Current.CancellationToken);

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
        var files = await _git.GetCommitFilesAsync(await _git.GetLocationAsync(_repository.Path), head.Comparison, TestContext.Current.CancellationToken);

        var kindLetters = new Dictionary<FileChangeKind, string> { [FileChangeKind.Added] = "A", [FileChangeKind.Renamed] = "R" };
        files.Select(file => $"{kindLetters[file.Kind]} {file.Path} {file.OriginalPath}".Trim()).Should().Equal(expectedFile);
    }

    [Fact]
    public async Task FileComparisons_ForStashWithUntrackedFiles_ListTrackedAndUntrackedFiles()
    {
        _repository.CommitFile("file.txt", "content");
        _repository.WriteFile("file.txt", "changed");
        _repository.WriteFile("new.txt", "new");
        _repository.RunGit(["stash", "push", "--include-untracked"]);
        var location = await _git.GetLocationAsync(_repository.Path);
        var stash = (await _git.GetStashesAsync(_repository.Path, TestContext.Current.CancellationToken))[0];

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
        var head = _repository.RunGit(["rev-parse", "HEAD"]).Trim();
        await _git.ReadLogAsync(_repository.Path, head, commits.Add, TestContext.Current.CancellationToken);
        return commits;
    }

    private async Task<Dictionary<string, IReadOnlyList<CommitLabel>>> ReadLabelsBySubjectAsync() =>
        (await ReadLogAsync()).ToDictionary(commit => commit.Subject, commit => commit.Labels);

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
