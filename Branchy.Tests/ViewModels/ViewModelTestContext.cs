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
    /// The answer to every question about a discard.
    /// </summary>
    public bool ConfirmsDiscard { get; set; }

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync()
    {
        var repository = await Repository.OpenAsync(Git, "repo");
        return new WorkspaceViewModel(repository, FileWatcher, ConfirmDiscardAsync, Time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindow() =>
        new(Git, new FakeFileDialogService(), FileWatcher, Settings, ConfirmDiscardAsync, Time, ErrorBanner);

    private Task<bool> ConfirmDiscardAsync(string question) => Task.FromResult(ConfirmsDiscard);
}
