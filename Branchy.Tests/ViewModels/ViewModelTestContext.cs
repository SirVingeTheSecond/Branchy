using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Branchy.Tests.ViewModels;

public class ViewModelTestContext
{
    private readonly FakeFileWatcherService _fileWatcher = new();
    private readonly FakeTimeProvider _time = new();

    public FakeGitService Git { get; } = new();

    public FakeSettingsService Settings { get; } = new();

    public ErrorBannerViewModel ErrorBanner { get; } = new();

    // The answer to every confirmation.
    public bool Confirms { get; set; }

    public Task<WorkspaceViewModel> OpenWorkspaceAsync() => OpenWorkspaceAsync(Git, "repo");

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync(IGitService git, string folder)
    {
        var repository = await Repository.OpenAsync(git, folder);
        return new WorkspaceViewModel(repository, _fileWatcher, ConfirmAsync, (_, _) => Task.CompletedTask, _time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindowViewModel() =>
        new(Git, new FakeFileDialogService(), _fileWatcher, Settings, ConfirmAsync, (_, _) => Task.CompletedTask, _time, ErrorBanner);

    private Task<bool> ConfirmAsync(Confirmation confirmation) => Task.FromResult(Confirms);
}
