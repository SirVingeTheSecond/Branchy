using Branchy.Models;
using Branchy.Services;
using Branchy.Tests.Fakes;
using Branchy.ViewModels;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Branchy.Tests.ViewModels;

public class ViewModelTestContext
{
    private readonly FakeFileWatcherService _fileWatcher = new();
    private readonly FakeTimeProvider _time = new();

    public FakeGitService Git { get; } = new();

    public FakeSettingsService Settings { get; } = new();

    public ErrorBannerViewModel ErrorBanner { get; } = new();

    public Func<Confirmation, bool> Answer { get; set; } = _ => false;

    public List<Confirmation> Confirmations { get; } = [];

    private Dialogs Dialogs => new(
        ConfirmAsync,
        (_, _) => Task.CompletedTask,
        _ => Task.CompletedTask,
        () => Task.FromResult<StashRequest?>(null),
        () => Task.FromResult<string?>(null));

    public Task<WorkspaceViewModel> OpenWorkspaceAsync() => OpenWorkspaceAsync(Git, "repo");

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync(IGitService git, string folder)
    {
        var repository = await Repository.OpenAsync(git, folder);
        return new WorkspaceViewModel(repository, _fileWatcher, Dialogs, _time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindowViewModel() =>
        new(Git, _fileWatcher, Settings, Dialogs, _time, ErrorBanner);

    // The message box reads MERGE_MSG after the head read that found the merge.
    // The diff of the first conflict is read after the workspace opens.
    // A diff read that runs while an abort rewrites the file fails and fills the error banner.
    public static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private Task<bool> ConfirmAsync(Confirmation confirmation)
    {
        Confirmations.Add(confirmation);
        return Task.FromResult(Answer(confirmation));
    }
}
