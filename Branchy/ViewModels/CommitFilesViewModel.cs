using Branchy.Git;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class CommitFilesViewModel(Repository repository, ErrorBannerViewModel errorBanner) : ViewModelBase(errorBanner)
{
    private readonly LatestRead _filesRead = new();
    private IReadOnlyList<CommitComparison> _comparisons = [];

    [ObservableProperty]
    public partial IReadOnlyList<CommitFileChangeViewModel> Files { get; private set; } = [];

    [ObservableProperty]
    public partial CommitFileChangeViewModel? SelectedFile { get; set; }

    public Task LatestShow { get; private set; } = Task.CompletedTask;

    // A reload of the history selects the same commit again and keeps its files and the selected file.
    // A stash with untracked files shows the files of two comparisons in one list.
    public Task ShowAsync(IReadOnlyList<CommitComparison> comparisons)
    {
        if (comparisons.SequenceEqual(_comparisons))
        {
            return LatestShow;
        }

        _comparisons = comparisons;
        Show([]);
        if (comparisons.Count == 0)
        {
            _filesRead.Cancel();
            LatestShow = Task.CompletedTask;
            return LatestShow;
        }

        LatestShow = ReportFailuresAsync(() => _filesRead.RunAsync(token => ReadFilesAsync(comparisons, token), Show));
        return LatestShow;
    }

    public override void Dispose() => _filesRead.Cancel();

    private async Task<IReadOnlyList<CommitFileChangeViewModel>> ReadFilesAsync(IReadOnlyList<CommitComparison> comparisons, CancellationToken cancellationToken)
    {
        var files = new List<CommitFileChangeViewModel>();
        foreach (var comparison in comparisons)
        {
            var changes = await repository.GetCommitFilesAsync(comparison, cancellationToken);
            files.AddRange(changes.Select(file => new CommitFileChangeViewModel(comparison, file)));
        }

        return files;
    }

    private void Show(IReadOnlyList<CommitFileChangeViewModel> files)
    {
        Files = files;
        SelectedFile = files.FirstOrDefault();
    }
}
