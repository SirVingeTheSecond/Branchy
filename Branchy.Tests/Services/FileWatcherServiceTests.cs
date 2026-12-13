using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class FileWatcherServiceTests : IDisposable
{
    private static readonly TimeSpan QuietTime = FileWatcherService.DebounceDelay * 3;

    private readonly TempGitRepository _repository = new();
    private readonly GitCliService _git = new();
    private readonly FileWatcherService _watcher = new();
    private int _changes;

    public FileWatcherServiceTests()
    {
        _repository.CommitFile("file.txt", "before");
        _watcher.Changed += () => Interlocked.Increment(ref _changes);
    }

    // Branchy resumes the watcher after its own command and the read after it.
    // Windows delivers the command's file events during that read.
    [Fact]
    public async Task Resume_AfterAGitCommandDuringThePause_IgnoresTheCommandsChanges()
    {
        await WatchAsync(_repository.Path);
        _repository.WriteFile("file.txt", "after");
        await ChangesAfterQuietAsync();
        _watcher.Pause();
        _repository.RunGit(["add", "file.txt"]);
        await ChangesAfterQuietAsync();

        _watcher.Resume();

        (await ChangesAfterQuietAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Resume_AfterAChangeSeenBeforeThePause_RaisesChanged()
    {
        await WatchAsync(_repository.Path);
        _repository.WriteFile("file.txt", "after");

        // The watcher sees the change within the debounce delay but has not reported it yet.
        await Task.Delay(FileWatcherService.DebounceDelay / 3, TestContext.Current.CancellationToken);
        _watcher.Pause();
        var changesWhilePaused = await ChangesAfterQuietAsync();

        _watcher.Resume();

        changesWhilePaused.Should().Be(0);
        (await ChangesAfterQuietAsync()).Should().Be(1);
    }

    [Fact]
    public async Task Watch_WithTheIndexLockOfAnotherGit_WaitsUntilTheLockIsGone()
    {
        await WatchAsync(_repository.Path);
        var indexLock = _repository.FullPath(".git/index.lock");
        await File.WriteAllTextAsync(indexLock, string.Empty, TestContext.Current.CancellationToken);
        _repository.WriteFile("file.txt", "after");
        var changesWhileLocked = await ChangesAfterQuietAsync();

        File.Delete(indexLock);

        changesWhileLocked.Should().Be(0);
        (await ChangesAfterQuietAsync()).Should().Be(1);
    }

    // A linked worktree keeps its index in the main repository's git folder.
    // Staging a file there changes nothing inside the linked working tree.
    [Fact]
    public async Task Watch_InALinkedWorktree_RaisesChangedWhenAFileIsStaged()
    {
        var linked = _repository.AddLinkedWorktree();
        await File.WriteAllTextAsync(Path.Combine(linked, "file.txt"), "after", TestContext.Current.CancellationToken);
        await WatchAsync(linked);

        _repository.RunGit(["-C", linked, "add", "file.txt"]);

        (await ChangesAfterQuietAsync()).Should().Be(1);
    }

    // "git merge --quit" ends the merge and leaves HEAD, the index and the working tree as they are.
    // A merge in a linked worktree keeps MERGE_HEAD in the worktree's own git folder.
    [Fact]
    public async Task Watch_InALinkedWorktreeWhenAMergeIsQuit_RaisesChanged()
    {
        _repository.CommitConflictingBranches();
        var linked = _repository.AddLinkedWorktree();
        _repository.StopOnConflict(linked, "merge", "other");
        await WatchAsync(linked);

        _repository.RunGit(["-C", linked, "merge", "--quit"]);

        (await ChangesAfterQuietAsync()).Should().Be(1);
    }

    // Dropping an older stash leaves refs/stash on the same commit.
    // Git still writes refs/stash again and the watched refs folder sees the drop.
    [Fact]
    public async Task Watch_OlderStashDropped_RaisesChanged()
    {
        _repository.WriteFile("file.txt", "first");
        _repository.RunGit(["stash"]);
        _repository.WriteFile("file.txt", "second");
        _repository.RunGit(["stash"]);
        await WatchAsync(_repository.Path);

        _repository.RunGit(["stash", "drop", "stash@{1}"]);

        (await ChangesAfterQuietAsync()).Should().Be(1);
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _repository.Dispose();
    }

    private async Task WatchAsync(string folder) => _watcher.Watch(await _git.GetFoldersAsync(folder));

    private async Task<int> ChangesAfterQuietAsync()
    {
        await Task.Delay(QuietTime, TestContext.Current.CancellationToken);
        return Interlocked.Exchange(ref _changes, 0);
    }
}
