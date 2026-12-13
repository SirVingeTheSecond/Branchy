using Branchy.Services;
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
    public async Task OpenCommand_WithARepositoryFolder_OpensItAndRemembersIt()
    {
        using var main = _context.CreateMainWindowViewModel();
        main.PathInput = _folder.FullName;

        await main.OpenRepositoryCommand.ExecuteAsync(null);

        main.Workspace!.Repository.Location.WorkingTree.Should().Be(_folder.FullName);
        _context.Settings.RecentRepositories.Should().Equal(_folder.FullName);
    }

    [Fact]
    public async Task OpenCommand_WithAFolderThatDoesNotExist_ShowsAnErrorAndKeepsTheOpenRepository()
    {
        using var main = _context.CreateMainWindowViewModel();
        main.PathInput = _folder.FullName;
        await main.OpenRepositoryCommand.ExecuteAsync(null);
        var workspace = main.Workspace;
        main.PathInput = Path.Combine(_folder.FullName, "missing");

        await main.OpenRepositoryCommand.ExecuteAsync(null);

        main.Workspace.Should().BeSameAs(workspace);
        _context.ErrorBanner.HasMessage.Should().BeTrue();
    }

    [Fact]
    public async Task TrustRepositoryCommand_AfterAnUntrustedOpen_TrustsAndOpensTheRepository()
    {
        using var main = _context.CreateMainWindowViewModel();
        var subfolder = _folder.CreateSubdirectory("src");
        main.PathInput = subfolder.FullName;
        _context.Git.NextFailure = new GitException($"fatal: detected dubious ownership in repository at '{_folder.FullName}'");
        await main.OpenRepositoryCommand.ExecuteAsync(null);

        await main.TrustRepositoryCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal($"trust {_folder.FullName}");
        main.Workspace.Should().NotBeNull();
        main.CanTrustRepository.Should().BeFalse();
    }

    [Fact]
    public async Task OpenCommand_WithAnotherRepository_WatchesTheNewRepository()
    {
        using var main = _context.CreateMainWindowViewModel();
        var otherFolder = _folder.CreateSubdirectory("other");
        main.PathInput = _folder.FullName;
        await main.OpenRepositoryCommand.ExecuteAsync(null);

        main.PathInput = otherFolder.FullName;
        await main.OpenRepositoryCommand.ExecuteAsync(null);

        _context.FileWatcher.WatchedLocation!.WorkingTree.Should().Be(otherFolder.FullName);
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
        using var main = _context.CreateMainWindowViewModel();

        foreach (var name in opened)
        {
            await OpenAsync(main, _folder.CreateSubdirectory(name).FullName);
        }

        main.RecentRepositories.Should().Equal(recent.Select(name => Path.Combine(_folder.FullName, name)));
        _context.Settings.RecentRepositories.Should().Equal(main.RecentRepositories);
    }

    private static async Task OpenAsync(MainWindowViewModel main, string folder)
    {
        main.PathInput = folder;
        await main.OpenRepositoryCommand.ExecuteAsync(null);
    }
}
