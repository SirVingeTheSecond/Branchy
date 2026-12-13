using Branchy.Models;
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
    /// Answers each confirmation.
    /// </summary>
    public Func<Confirmation, bool> Answer { get; set; } = _ => false;

    /// <summary>
    /// Every confirmation asked, in order.
    /// </summary>
    public List<Confirmation> Confirmations { get; } = [];

    /// <summary>
    /// The answers the name window submits in order until the view model accepts one or none is left.
    /// </summary>
    public Queue<BranchNameAnswer> BranchNameAnswers { get; } = new();

    /// <summary>
    /// What the view model returned for each submitted answer: why it refused it, or null.
    /// </summary>
    public List<string?> BranchNameRefusals { get; } = [];

    /// <summary>
    /// The files the view models asked the operating system to open, as full paths.
    /// </summary>
    public List<string> OpenedFiles { get; } = [];

    /// <summary>
    /// The answer to every stash window.
    /// </summary>
    public StashRequest? StashRequest { get; set; }

    /// <summary>
    /// Records each window the view models open and answers it as the properties above say.
    /// </summary>
    public Dialogs Dialogs => new(ConfirmAsync, AskBranchNameAsync, OpenFileAsync, AskStashAsync);

    public Task<WorkspaceViewModel> OpenWorkspaceAsync() => OpenWorkspaceAsync(Git, "repo");

    public async Task<WorkspaceViewModel> OpenWorkspaceAsync(IGitService git, string folder)
    {
        var repository = await Repository.OpenAsync(git, folder);
        return new WorkspaceViewModel(repository, FileWatcher, Dialogs, Time, ErrorBanner);
    }

    public MainWindowViewModel CreateMainWindow() =>
        new(Git, new FakeFileDialogService(), FileWatcher, Settings, Dialogs, Time, ErrorBanner);

    private Task<bool> ConfirmAsync(Confirmation confirmation)
    {
        Confirmations.Add(confirmation);
        return Task.FromResult(Answer(confirmation));
    }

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

    private Task<StashRequest?> AskStashAsync() => Task.FromResult(StashRequest);

    private Task OpenFileAsync(string path)
    {
        OpenedFiles.Add(path);
        return Task.CompletedTask;
    }
}
