using Branchy.Models;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class WorkspaceViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task SetWindowActive_AfterBeingInactive_RefreshesTheIndexOnTheNextRefreshOnly()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var indexRefreshesAfterOpen = _context.Git.IndexRefreshes;
        workspace.SetWindowActive(false);
        workspace.SetWindowActive(true);

        await workspace.RefreshCommand.ExecuteAsync(null);
        await workspace.RefreshCommand.ExecuteAsync(null);

        (_context.Git.IndexRefreshes - indexRefreshesAfterOpen).Should().Be(1);
    }

    [Fact]
    public async Task CancelRemoteCommand_WhileAPushRuns_StopsItWithoutAnError()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        _context.Git.HoldNextCommand = new TaskCompletionSource();
        var push = workspace.PushCommand.ExecuteAsync(null);

        workspace.CancelRemoteCommand.Execute(null);
        await push;

        workspace.IsRemoteRunning.Should().BeFalse();
        _context.ErrorBanner.HasMessage.Should().BeFalse();
    }

    [Fact]
    public async Task PullCommand_WhileItRuns_PausesTheWatcher()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var holdPull = new TaskCompletionSource();
        _context.Git.HoldNextCommand = holdPull;

        var pull = workspace.PullCommand.ExecuteAsync(null);
        var pausedWhileRunning = _context.FileWatcher.IsPaused;
        holdPull.SetResult();
        await pull;

        pausedWhileRunning.Should().BeTrue();
        _context.FileWatcher.IsPaused.Should().BeFalse();
    }

    [Fact]
    public async Task UnstagedChanges_AfterTheFileWatcherReportsAChange_ListsTheNewFile()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        _context.Git.Status = _context.Git.Status with { Changes = [new FileChange("file.txt", FileChangeKind.Untracked, IsStaged: false)] };

        _context.FileWatcher.RaiseChanged();

        workspace.Changes.UnstagedChanges.Select(change => change.Path).Should().Equal("file.txt");
    }
}
