using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

public partial class CommitFilesViewModel(Repository repository, ErrorBannerViewModel errorBanner) : ViewModelBase(errorBanner)
{
    private readonly LatestRead _filesRead = new();
    private IReadOnlyList<CommitComparison> _comparisons = [];

    [ObservableProperty]
    public partial IReadOnlyList<CommitFileViewModel> Files { get; private set; } = [];

    [ObservableProperty]
    public partial CommitFileViewModel? SelectedFile { get; set; }

    public Task LatestLoad { get; private set; } = Task.CompletedTask;

    // A reload of the history selects the same commit again and keeps its files and the selected file.
    // A stash with untracked files shows the files of two comparisons in one list.
    public Task ShowAsync(IReadOnlyList<CommitComparison> comparisons)
    {
        if (comparisons.SequenceEqual(_comparisons))
        {
            return LatestLoad;
        }

        _comparisons = comparisons;
        Show([]);
        if (comparisons.Count == 0)
        {
            _filesRead.Cancel();
            LatestLoad = Task.CompletedTask;
            return LatestLoad;
        }

        LatestLoad = ReportFailuresAsync(() => _filesRead.RunAsync(token => ReadFilesAsync(comparisons, token), Show));
        return LatestLoad;
    }

    public override void Dispose() => _filesRead.Cancel();

    private async Task<IReadOnlyList<CommitFileViewModel>> ReadFilesAsync(IReadOnlyList<CommitComparison> comparisons, CancellationToken cancellationToken)
    {
        var files = new List<CommitFileViewModel>();
        foreach (var comparison in comparisons)
        {
            var changes = await repository.GetCommitFilesAsync(comparison, cancellationToken);
            files.AddRange(changes.Select(file => new CommitFileViewModel(comparison, file)));
        }

        return files;
    }

    private void Show(IReadOnlyList<CommitFileViewModel> files)
    {
        Files = files;
        SelectedFile = files.FirstOrDefault();
    }
}
