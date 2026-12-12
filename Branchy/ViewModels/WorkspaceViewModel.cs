using System.ComponentModel;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// The panels of one open repository.
/// It exists only while the repository is open.
/// It watches the repository's folder while it exists.
/// </summary>
public sealed class WorkspaceViewModel : ViewModelBase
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
        Commit = new CommitViewModel(repository, errorBanner);

        RefreshCommand = CreateCommand(repository.RefreshAsync);
        PullCommand = CreateCommand(repository.PullAsync);
        PushCommand = CreateCommand(repository.PushAsync);

        Changes.PropertyChanged += OnChangesPropertyChanged;
        repository.SnapshotChanged += OnSnapshotChanged;
        // Branchy refreshes after its own commands anyway.
        fileWatcher.Changed += OnFolderChanged;
        fileWatcher.Watch(repository.Path);
    }

    public Repository Repository { get; }

    public ChangesViewModel Changes { get; }

    public BranchesViewModel Branches { get; }

    public DiffViewModel Diff { get; }

    public CommitViewModel Commit { get; }

    /// <summary>
    /// The current branch and how many commits it is ahead of and behind its upstream.
    /// It reads like "main +1/-0".
    /// </summary>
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
        _fileWatcher.Changed -= OnFolderChanged;
        Repository.SnapshotChanged -= OnSnapshotChanged;
        Changes.PropertyChanged -= OnChangesPropertyChanged;
        Changes.Dispose();
        Branches.Dispose();
        Diff.Dispose();
        Commit.Dispose();
    }

    private void OnFolderChanged() => RefreshCommand.Execute(null);

    private void OnSnapshotChanged() => OnPropertyChanged(nameof(BranchText));

    private void OnChangesPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ChangesViewModel.SelectedChange))
        {
            _ = Diff.ShowAsync(Changes.SelectedChange);
        }
    }
}
