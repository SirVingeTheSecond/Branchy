using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class WorkspaceViewModelTests
{
    private static readonly Dictionary<string, GitOperation> Operations = new()
    {
        ["pull"] = GitOperation.Pull,
        ["stage"] = GitOperation.StageAll,
        ["push"] = GitOperation.Push,
        ["fetch"] = GitOperation.Fetch
    };

    private readonly ViewModelTestContext _context = new();

    // A push and a fetch leave the index and the working tree alone.
    // A change made outside Branchy meanwhile is therefore never Branchy's own.
    [Theory]
    [InlineData("pull", false, true)]
    [InlineData("stage", false, true)]
    [InlineData("stage", true, true)]
    [InlineData("push", false, false)]
    [InlineData("fetch", false, false)]
    public Task FileWatcher_DuringAnOperation_IsPausedOnlyWhileTheIndexIsInUse(string operation, bool fails, bool isPaused) => UIThread.Run(async () =>
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var hold = new TaskCompletionSource();
        _context.Git.NextCommandHold = hold;
        _context.Git.NextFailure = fails ? new GitException("fatal: failed") : null;

        var run = workspace.Repository.RunAsync(Operations[operation], TestContext.Current.CancellationToken);
        var isPausedDuring = _context.FileWatcher.IsPaused;
        hold.SetResult();
        var failure = await Record.ExceptionAsync(() => run);

        isPausedDuring.Should().Be(isPaused);
        (failure is GitException).Should().Be(fails);
        _context.FileWatcher.IsPaused.Should().BeFalse();
    });
}
