using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Lists the staged and the unstaged changes in two sections.
/// A file changed in both the index and the working tree is in both.
/// At most one file is selected across the two sections.
/// </summary>
public sealed class ChangesViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private FileChangeViewModel? _selectedStagedChange;
    private FileChangeViewModel? _selectedUnstagedChange;

    public ChangesViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        StageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Stage(_selectedUnstagedChange!.Change)), () => _selectedUnstagedChange is not null);
        UnstageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Unstage(_selectedStagedChange!.Change)), () => _selectedStagedChange is not null);
        DiscardCommand = CreateCommand(() => repository.RunAsync(GitOperation.Discard(_selectedUnstagedChange!.Change)), () => _selectedUnstagedChange is not null);
        StageAllCommand = CreateCommand(() => repository.RunAsync(GitOperation.StageAll));
        UnstageAllCommand = CreateCommand(() => repository.RunAsync(GitOperation.UnstageAll));

        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<FileChangeViewModel> StagedChanges { get; } = [];

    public ObservableCollection<FileChangeViewModel> UnstagedChanges { get; } = [];

    public FileChangeViewModel? SelectedStagedChange
    {
        get => _selectedStagedChange;
        set => Select(ref _selectedStagedChange, value, ref _selectedUnstagedChange);
    }

    public FileChangeViewModel? SelectedUnstagedChange
    {
        get => _selectedUnstagedChange;
        set => Select(ref _selectedUnstagedChange, value, ref _selectedStagedChange);
    }

    public FileChangeViewModel? SelectedChange => _selectedStagedChange ?? _selectedUnstagedChange;

    public int StagedCount => StagedChanges.Count;

    public int UnstagedCount => UnstagedChanges.Count;

    public bool HasStagedChanges => StagedCount > 0;

    public bool HasUnstagedChanges => UnstagedCount > 0;

    public bool IsClean => !HasStagedChanges && !HasUnstagedChanges;

    public IAsyncRelayCommand StageCommand { get; }

    public IAsyncRelayCommand UnstageCommand { get; }

    public IAsyncRelayCommand DiscardCommand { get; }

    public IAsyncRelayCommand StageAllCommand { get; }

    public IAsyncRelayCommand UnstageAllCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    /// <summary>
    /// Replaces the lists and keeps the selected file selected.
    /// A file that moved to the other section is selected there.
    /// </summary>
    private void Update()
    {
        var status = _repository.Snapshot.Status;
        var selectedPath = SelectedChange?.Path;
        var wasStaged = _selectedStagedChange is not null;

        StagedChanges.Clear();
        UnstagedChanges.Clear();
        foreach (var change in status.Changes)
        {
            (change.IsStaged ? StagedChanges : UnstagedChanges).Add(new FileChangeViewModel(change));
        }

        var staged = StagedChanges.FirstOrDefault(change => change.Path == selectedPath);
        var unstaged = UnstagedChanges.FirstOrDefault(change => change.Path == selectedPath);
        if (staged is not null && (wasStaged || unstaged is null))
        {
            SelectedStagedChange = staged;
        }
        else if (unstaged is not null)
        {
            SelectedUnstagedChange = unstaged;
        }
        else
        {
            SelectedStagedChange = null;
            SelectedUnstagedChange = null;
        }

        OnPropertyChanged(nameof(StagedCount));
        OnPropertyChanged(nameof(UnstagedCount));
        OnPropertyChanged(nameof(HasStagedChanges));
        OnPropertyChanged(nameof(HasUnstagedChanges));
        OnPropertyChanged(nameof(IsClean));
    }

    // Selecting a file in one section clears the selection in the other.
    private void Select(ref FileChangeViewModel? selection, FileChangeViewModel? value, ref FileChangeViewModel? otherSelection)
    {
        if (selection == value)
        {
            return;
        }

        selection = value;
        if (value is not null)
        {
            otherSelection = null;
        }

        OnPropertyChanged(nameof(SelectedStagedChange));
        OnPropertyChanged(nameof(SelectedUnstagedChange));
        OnPropertyChanged(nameof(SelectedChange));
        StageCommand.NotifyCanExecuteChanged();
        UnstageCommand.NotifyCanExecuteChanged();
        DiscardCommand.NotifyCanExecuteChanged();
    }
}
