using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class FileWatcherServiceTests : IDisposable
{
    private static readonly TimeSpan QuietTime = FileWatcherService.DebounceDelay * 3;

    private readonly TempGitRepository _repository = new();
    private readonly FileWatcherService _watcher = new();
    private int _changes;

    public FileWatcherServiceTests()
    {
        _repository.CommitFile("file.txt", "before");
        _watcher.Changed += () => Interlocked.Increment(ref _changes);
        _watcher.Watch(_repository.Path);
    }

    // Branchy resumes the watcher after its own command and the read after it.
    // Windows delivers the command's file events during that read.
    [Fact]
    public async Task Resume_AfterAGitCommandDuringThePause_IgnoresTheCommandsChanges()
    {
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
        _repository.WriteFile("file.txt", "after");

        // The watcher sees the change within the debounce delay but has not reported it yet.
        await Task.Delay(FileWatcherService.DebounceDelay / 3, TestContext.Current.CancellationToken);
        _watcher.Pause();
        var changesWhilePaused = await ChangesAfterQuietAsync();

        _watcher.Resume();

        changesWhilePaused.Should().Be(0);
        (await ChangesAfterQuietAsync()).Should().Be(1);
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _repository.Dispose();
    }

    private async Task<int> ChangesAfterQuietAsync()
    {
        await Task.Delay(QuietTime, TestContext.Current.CancellationToken);
        return Interlocked.Exchange(ref _changes, 0);
    }
}
