using System.ComponentModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public class WorkspaceViewModel : ViewModelBase
{
    private readonly IFileWatcherService _fileWatcher;

    public WorkspaceViewModel(Repository repository, IFileWatcherService fileWatcher, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        Repository = repository;
        _fileWatcher = fileWatcher;
        Changes = new ChangesViewModel(repository, errorBanner);
        Branches = new BranchesViewModel(repository, errorBanner);
        Diff = new DiffViewModel(repository, errorBanner);
        CommitMessage = new CommitMessageViewModel(repository, errorBanner);

        RefreshCommand = CreateCommand(repository.RefreshAsync);
        PullCommand = CreateCommand(repository.PullAsync);
        PushCommand = CreateCommand(repository.PushAsync);

        Changes.PropertyChanged += OnChangesPropertyChanged;
        repository.SnapshotChanged += OnSnapshotChanged;
        // Branchy refreshes after its own commands anyway.
        fileWatcher.Changed += OnFilesChanged;
        fileWatcher.Watch(repository.Path);
    }

    public Repository Repository { get; }

    public ChangesViewModel Changes { get; }

    public BranchesViewModel Branches { get; }

    public DiffViewModel Diff { get; }

    public CommitMessageViewModel CommitMessage { get; }

    public string BranchText
    {
        get
        {
            var branch = Repository.Snapshot.Status.Branch;
            return $"{branch.Name} +{branch.AheadBy}/-{branch.BehindBy}";
        }
    }

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand PullCommand { get; }

    public IAsyncRelayCommand PushCommand { get; }

    public override void Dispose()
    {
        _fileWatcher.Stop();
        _fileWatcher.Changed -= OnFilesChanged;
        Repository.SnapshotChanged -= OnSnapshotChanged;
        Changes.PropertyChanged -= OnChangesPropertyChanged;
        Changes.Dispose();
        Branches.Dispose();
        Diff.Dispose();
        CommitMessage.Dispose();
    }

    private void OnFilesChanged() => RefreshCommand.Execute(null);

    private void OnSnapshotChanged() => OnPropertyChanged(nameof(BranchText));

    private void OnChangesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChangesViewModel.SelectedChange))
        {
            _ = Diff.ShowAsync(Changes.SelectedChange);
        }
    }
}
