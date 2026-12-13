using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class CommitFilesViewModel(Repository repository, ErrorBannerViewModel errorBanner) : ViewModelBase(errorBanner)
{
    private readonly LatestRead _filesRead = new();
    private string? _commitId;

    [ObservableProperty]
    public partial IReadOnlyList<CommitFileChangeViewModel> Files { get; private set; } = [];

    [ObservableProperty]
    public partial CommitFileChangeViewModel? SelectedFile { get; set; }

    public Task LatestShow { get; private set; } = Task.CompletedTask;

    // A reload of the history selects the same commit again and keeps its files and the selected file.
    public Task ShowAsync(Commit? commit)
    {
        if (commit?.Id == _commitId)
        {
            return LatestShow;
        }

        _commitId = commit?.Id;
        Show([]);
        if (commit is null)
        {
            _filesRead.Cancel();
            LatestShow = Task.CompletedTask;
            return LatestShow;
        }

        LatestShow = ReportFailuresAsync(() => _filesRead.RunAsync(
            token => repository.GetCommitFilesAsync(commit.Comparison, token),
            files => Show([.. files.Select(file => new CommitFileChangeViewModel(commit.Comparison, file))])));
        return LatestShow;
    }

    public override void Dispose() => _filesRead.Cancel();

    private void Show(IReadOnlyList<CommitFileChangeViewModel> files)
    {
        Files = files;
        SelectedFile = files.FirstOrDefault();
    }
}
