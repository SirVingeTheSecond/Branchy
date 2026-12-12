using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class MainWindowViewModelTests : IDisposable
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
        using var main = _context.CreateMainWindow();
        main.PathInput = _folder.FullName;

        await main.OpenCommand.ExecuteAsync(null);

        main.Workspace!.Repository.Path.Should().Be(_folder.FullName);
        _context.Settings.LastRepositoryPath.Should().Be(_folder.FullName);
        _context.FileWatcher.WatchedPath.Should().Be(_folder.FullName);
    }

    [Fact]
    public async Task OpenCommand_WithAFolderThatDoesNotExist_ShowsAnErrorAndKeepsTheOpenRepository()
    {
        using var main = _context.CreateMainWindow();
        main.PathInput = _folder.FullName;
        await main.OpenCommand.ExecuteAsync(null);
        var workspace = main.Workspace;
        main.PathInput = Path.Combine(_folder.FullName, "missing");

        await main.OpenCommand.ExecuteAsync(null);

        main.Workspace.Should().BeSameAs(workspace);
        _context.ErrorBanner.HasMessage.Should().BeTrue();
    }

    [Fact]
    public async Task TrustRepositoryCommand_AfterAnUntrustedOpen_TrustsAndOpensTheRepository()
    {
        using var main = _context.CreateMainWindow();
        var subfolder = _folder.CreateSubdirectory("src");
        main.PathInput = subfolder.FullName;
        _context.Git.NextFailure = new GitException($"fatal: detected dubious ownership in repository at '{_folder.FullName}'");
        await main.OpenCommand.ExecuteAsync(null);

        await main.TrustRepositoryCommand.ExecuteAsync(null);

        _context.Git.Commands.Should().Equal($"trust {_folder.FullName}");
        main.Workspace.Should().NotBeNull();
        main.CanTrustRepository.Should().BeFalse();
    }

    [Fact]
    public async Task OpenCommand_WithAnotherRepository_WatchesTheNewRepository()
    {
        using var main = _context.CreateMainWindow();
        var otherFolder = _folder.CreateSubdirectory("other");
        main.PathInput = _folder.FullName;
        await main.OpenCommand.ExecuteAsync(null);

        main.PathInput = otherFolder.FullName;
        await main.OpenCommand.ExecuteAsync(null);

        _context.FileWatcher.WatchedPath.Should().Be(otherFolder.FullName);
    }

    [Fact]
    public async Task CanTrustRepository_AfterTheBannerIsDismissed_IsFalse()
    {
        using var main = _context.CreateMainWindow();
        main.PathInput = _folder.FullName;
        _context.Git.NextFailure = new GitException($"fatal: detected dubious ownership in repository at '{_folder.FullName}'");
        await main.OpenCommand.ExecuteAsync(null);

        _context.ErrorBanner.DismissCommand.Execute(null);

        main.CanTrustRepository.Should().BeFalse();
    }

    [Fact]
    public async Task OpenLastRepositoryCommand_WithAFolderDeletedSinceTheLastRun_ForgetsIt()
    {
        using var main = _context.CreateMainWindow();
        _context.Settings.LastRepositoryPath = Path.Combine(_folder.FullName, "deleted");

        await main.OpenLastRepositoryCommand.ExecuteAsync(null);

        main.Workspace.Should().BeNull();
        _context.Settings.LastRepositoryPath.Should().BeNull();
        _context.ErrorBanner.HasMessage.Should().BeFalse();
    }

}
