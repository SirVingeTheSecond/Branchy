using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Services;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class MainWindowViewModelTests : IDisposable
{
    private readonly ViewModelTestContext _context = new();
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("branchy-folder-");

    public void Dispose()
    {
        _folder.Delete(recursive: true);
    }

    [Fact]
    public async Task OpenRecentCommand_WithARepositoryFolder_OpensIt()
    {
        using var main = _context.CreateMainWindow();

        await main.OpenRecentCommand.ExecuteAsync(_folder.FullName);

        main.Workspace!.Repository.Path.Should().Be(_folder.FullName);
    }

    [Fact]
    public async Task OpenRecentCommand_WithAFolderThatDoesNotExist_ShowsAnErrorAndKeepsTheOpenRepository()
    {
        using var main = _context.CreateMainWindow();
        await main.OpenRecentCommand.ExecuteAsync(_folder.FullName);
        var workspace = main.Workspace;

        await main.OpenRecentCommand.ExecuteAsync(Path.Combine(_folder.FullName, "missing"));

        main.Workspace.Should().BeSameAs(workspace);
        _context.ErrorBanner.HasMessage.Should().BeTrue();
    }

    [Fact]
    public async Task TrustRepositoryCommand_AfterAnUntrustedOpen_TrustsAndOpensTheRepository()
    {
        using var main = _context.CreateMainWindow();
        var subfolder = _folder.CreateSubdirectory("src");
        _context.Git.NextFailure = new GitException($"fatal: detected dubious ownership in repository at '{_folder.FullName}'");
        await main.OpenRecentCommand.ExecuteAsync(subfolder.FullName);

        await main.TrustRepositoryCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal($"trust {_folder.FullName}");
        main.Workspace.Should().NotBeNull();
        main.CanTrustRepository.Should().BeFalse();
    }

    [Fact]
    public Task OpenRecentCommand_WhileAnEarlierOpenIsStillRunning_KeepsTheNewerRepository() => UiThread.Run(async () =>
    {
        using var main = _context.CreateMainWindow();
        var newerFolder = _folder.CreateSubdirectory("newer");
        var earlierStatus = new TaskCompletionSource<RepositoryStatus>();
        _context.Git.HoldNextStatus = earlierStatus;
        var earlierOpen = main.OpenRecentCommand.ExecuteAsync(_folder.FullName);
        await main.OpenRecentCommand.ExecuteAsync(newerFolder.FullName);

        earlierStatus.SetResult(_context.Git.Status);
        await earlierOpen;

        main.Workspace!.Repository.Path.Should().Be(newerFolder.FullName);
    });

    [Fact]
    public async Task OpenRecentCommand_WithAnotherRepository_WatchesTheNewRepository()
    {
        using var main = _context.CreateMainWindow();
        var otherFolder = _folder.CreateSubdirectory("other");
        await main.OpenRecentCommand.ExecuteAsync(_folder.FullName);

        await main.OpenRecentCommand.ExecuteAsync(otherFolder.FullName);

        _context.FileWatcher.WatchedFolders!.WorkingTree.Should().Be(otherFolder.FullName);
    }

    [Fact]
    public async Task CanTrustRepository_AfterTheBannerIsDismissed_IsFalse()
    {
        using var main = _context.CreateMainWindow();
        _context.Git.NextFailure = new GitException($"fatal: detected dubious ownership in repository at '{_folder.FullName}'");
        await main.OpenRecentCommand.ExecuteAsync(_folder.FullName);

        _context.ErrorBanner.DismissCommand.Execute(null);

        main.CanTrustRepository.Should().BeFalse();
    }

    [Fact]
    public async Task OpenLastRepositoryCommand_WithAFolderDeletedSinceTheLastRun_ForgetsIt()
    {
        _context.Settings.RecentRepositories = [Path.Combine(_folder.FullName, "deleted")];
        using var main = _context.CreateMainWindow();

        await main.OpenLastRepositoryCommand.ExecuteAsync(null);

        main.Workspace.Should().BeNull();
        _context.Settings.RecentRepositories.Should().BeEmpty();
        _context.ErrorBanner.HasMessage.Should().BeFalse();
    }

    public static TheoryData<string[], string[]> OpenedAndRecentFolders => new()
    {
        { ["a", "b"], ["b", "a"] },
        { ["a", "b", "a"], ["a", "b"] },
        {
            [.. Enumerable.Range(0, MainWindowViewModel.MaxRecentRepositories + 1).Select(index => $"{index}")],
            [.. Enumerable.Range(1, MainWindowViewModel.MaxRecentRepositories).Reverse().Select(index => $"{index}")]
        },
    };

    [Theory]
    [MemberData(nameof(OpenedAndRecentFolders))]
    public async Task RecentRepositories_AfterOpeningFolders_ListsTheNewestFirstOnceEachUpToTheBound(string[] opened, string[] recent)
    {
        using var main = _context.CreateMainWindow();

        foreach (var name in opened)
        {
            await main.OpenRecentCommand.ExecuteAsync(_folder.CreateSubdirectory(name).FullName);
        }

        main.RecentRepositories.Should().Equal(recent.Select(name => Path.Combine(_folder.FullName, name)));
        _context.Settings.RecentRepositories.Should().Equal(main.RecentRepositories);
    }

    [Fact]
    public async Task RecentRepositories_AfterOpeningAFolderInAnotherCase_ListsItOnce()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS(), "Only Windows and macOS compare file names without case.");
        using var main = _context.CreateMainWindow();
        var folder = _folder.CreateSubdirectory("repo").FullName;

        await main.OpenRecentCommand.ExecuteAsync(folder);
        await main.OpenRecentCommand.ExecuteAsync(folder.ToUpperInvariant());

        main.RecentRepositories.Should().Equal(folder.ToUpperInvariant());
    }

    [Fact]
    public async Task RecentRepositories_AfterOpeningAFolderThatDoesNotExist_DropsIt()
    {
        var missing = Path.Combine(_folder.FullName, "deleted");
        _context.Settings.RecentRepositories = [missing, _folder.FullName];
        using var main = _context.CreateMainWindow();

        await main.OpenRecentCommand.ExecuteAsync(missing);

        main.RecentRepositories.Should().Equal(_folder.FullName);
    }

    [Fact]
    public async Task OpenLastRepositoryCommand_WithRecentRepositories_OpensTheNewest()
    {
        var older = _folder.CreateSubdirectory("older").FullName;
        _context.Settings.RecentRepositories = [_folder.FullName, older];
        using var main = _context.CreateMainWindow();

        await main.OpenLastRepositoryCommand.ExecuteAsync(null);

        main.Workspace!.Repository.Path.Should().Be(_folder.FullName);
    }
}
