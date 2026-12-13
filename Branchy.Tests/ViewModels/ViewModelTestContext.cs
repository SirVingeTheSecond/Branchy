using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.ViewModels;
using Microsoft.Extensions.Time.Testing;

namespace Branchy.Tests.ViewModels;

public sealed class ViewModelTestContext
{
    public FakeGitService Git { get; } = new();

    public FakeFileWatcherService FileWatcher { get; } = new();

    public FakeSettingsService Settings { get; } = new();

    public FakeTimeProvider Time { get; } = new();

    public ErrorBannerViewModel ErrorBanner { get; } = new(new FakeLogService());

    /// <summary>
    /// The answer to every confirmation.
    /// </summary>
    public bool Confirms { get; set; }

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync()
    {
        var repository = await Repository.OpenAsync(Git, "repo");
        return new WorkspaceViewModel(repository, FileWatcher, ConfirmAsync, Time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindow() =>
        new(Git, new FakeFileDialogService(), FileWatcher, Settings, ConfirmAsync, Time, ErrorBanner);

    private Task<bool> ConfirmAsync(Confirmation confirmation) => Task.FromResult(Confirms);
}
