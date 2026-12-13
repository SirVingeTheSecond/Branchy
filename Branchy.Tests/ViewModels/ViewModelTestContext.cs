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

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync()
    {
        var repository = await Repository.OpenAsync(Git, "repo");
        return new WorkspaceViewModel(repository, _fileWatcher, ConfirmAsync, _time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindowViewModel() =>
        new(Git, new FakeFileDialogService(), _fileWatcher, Settings, ConfirmAsync, _time, ErrorBanner);

    private Task<bool> ConfirmAsync(Confirmation confirmation) => Task.FromResult(Confirms);
}
