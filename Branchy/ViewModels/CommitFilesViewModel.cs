using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class CommitFilesViewModel(Repository repository, ErrorBannerViewModel errorBanner) : ViewModelBase(errorBanner)
{
    private readonly LatestRead _filesRead = new();
    private string? _commitId;

    [ObservableProperty]
    public partial IReadOnlyList<CommitFileViewModel> Files { get; private set; } = [];

    [ObservableProperty]
    public partial CommitFileViewModel? SelectedFile { get; set; }

    public Task LatestLoad { get; private set; } = Task.CompletedTask;

    // A reload of the history selects the same commit again and keeps its files and the selected file.
    public Task ShowAsync(Commit? commit)
    {
        if (commit?.Id == _commitId)
        {
            return LatestLoad;
        }

        _commitId = commit?.Id;
        Show([]);
        if (commit is null)
        {
            _filesRead.Cancel();
            LatestLoad = Task.CompletedTask;
            return LatestLoad;
        }

        LatestLoad = ReportFailuresAsync(() => _filesRead.RunAsync(
            token => repository.GetCommitFilesAsync(commit, token),
            files => Show([.. files.Select(file => new CommitFileViewModel(commit, file))])));
        return LatestLoad;
    }

    public override void Dispose() => _filesRead.Cancel();

    private void Show(IReadOnlyList<CommitFileViewModel> files)
    {
        Files = files;
        SelectedFile = files.FirstOrDefault();
    }
}
