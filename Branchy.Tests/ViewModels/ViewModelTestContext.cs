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

    /// <summary>
    /// The answers the name window submits in order until the view model accepts one or none is left.
    /// </summary>
    public Queue<BranchNameAnswer> BranchNameAnswers { get; } = new();

    /// <summary>
    /// What the view model returned for each submitted answer: why it refused it, or null.
    /// </summary>
    public List<string?> BranchNameRefusals { get; } = [];

    public Task<WorkspaceViewModel> OpenWorkspaceAsync() => OpenWorkspaceAsync(Git, "repo");

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync(IGitService git, string folder)
    {
        var repository = await Repository.OpenAsync(git, folder);
        return new WorkspaceViewModel(repository, FileWatcher, ConfirmAsync, AskBranchNameAsync, Time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindow() =>
        new(Git, new FakeFileDialogService(), FileWatcher, Settings, ConfirmAsync, AskBranchNameAsync, Time, ErrorBanner);

    private Task<bool> ConfirmAsync(Confirmation confirmation) => Task.FromResult(Confirms);

    private async Task AskBranchNameAsync(BranchNameRequest request, Func<BranchNameAnswer, Task<string?>> submit)
    {
        while (BranchNameAnswers.TryDequeue(out var answer))
        {
            var refusal = await submit(answer);
            BranchNameRefusals.Add(refusal);
            if (refusal is null)
            {
                return;
            }
        }
    }
}
