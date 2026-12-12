using Branchy.Models;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class DiffViewModelTests
{
    private static readonly FileChange FirstFile = new("first.txt", FileChangeKind.Modified, IsStaged: false);
    private static readonly FileChange SecondFile = new("second.txt", FileChangeKind.Modified, IsStaged: false);

    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task ShowAsync_WithASlowerEarlierSelection_ShowsTheLaterSelection()
    {
        _context.Git.Status = _context.Git.Status with { Changes = [FirstFile, SecondFile] };
        using var workspace = await _context.OpenWorkspaceAsync();
        var slowFirstDiff = new TaskCompletionSource<string>();
        _context.Git.HoldNextDiff = slowFirstDiff;

        var firstLoad = workspace.Diff.ShowAsync(workspace.Changes.UnstagedChanges[0]);
        _context.Git.Diff = "second diff";
        await workspace.Diff.ShowAsync(workspace.Changes.UnstagedChanges[1]);
        slowFirstDiff.SetResult("first diff");
        await firstLoad;

        workspace.Diff.DiffText.Should().Be("second diff");
    }
}
