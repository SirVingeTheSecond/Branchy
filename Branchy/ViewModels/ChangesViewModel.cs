using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public class ChangesViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private FileChangeViewModel? _selectedStagedChange;
    private FileChangeViewModel? _selectedUnstagedChange;

    public ChangesViewModel(Repository repository, Func<Confirmation, Task<bool>> confirm, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirm = confirm;
        StageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Stage(_selectedUnstagedChange!.Change)), () => _selectedUnstagedChange is not null);
        UnstageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Unstage(_selectedStagedChange!.Change)), () => _selectedStagedChange is not null);
        DiscardCommand = CreateCommand(DiscardAsync, () => _selectedUnstagedChange is not null);
        StageAllCommand = CreateCommand(() => repository.RunAsync(GitOperation.StageAll));
        UnstageAllCommand = CreateCommand(() => repository.RunAsync(GitOperation.UnstageAll));

        OnSnapshotChanged();
        repository.SnapshotChanged += OnSnapshotChanged;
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

    public bool IsClean => StagedCount == 0 && UnstagedCount == 0;

    public IAsyncRelayCommand StageCommand { get; }

    public IAsyncRelayCommand UnstageCommand { get; }

    public IAsyncRelayCommand DiscardCommand { get; }

    public IAsyncRelayCommand StageAllCommand { get; }

    public IAsyncRelayCommand UnstageAllCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= OnSnapshotChanged;

    // The change is read before the question because a refresh can change the selection while the user decides.
    private async Task DiscardAsync()
    {
        var change = _selectedUnstagedChange!.Change;
        if (await _confirm(new Confirmation(DiscardQuestion(change), "Discard")))
        {
            await _repository.RunAsync(GitOperation.Discard(change));
        }
    }

    private static string DiscardQuestion(FileChange change) => change.Kind == FileChangeKind.Untracked
        ? $"Delete the untracked file {change.Path}? Git has no copy of it and it cannot be restored."
        : $"Discard the unstaged changes to {change.Path}? They cannot be restored.";

    private void OnSnapshotChanged()
    {
        var status = _repository.Snapshot.Status;
        var selectedPath = SelectedChange?.Path;
        var wasStaged = _selectedStagedChange is not null;
        var selectedRow = SelectedChange is { } selected ? ListOf(wasStaged).IndexOf(selected) : -1;

        StagedChanges.Clear();
        UnstagedChanges.Clear();
        foreach (var change in status.Changes)
        {
            ListOf(change.IsStaged).Add(new FileChangeViewModel(change));
        }

        var list = ListOf(wasStaged);
        var selection = list.FirstOrDefault(change => change.Path == selectedPath) ?? ChangeAtRow(list, selectedRow);
        if (wasStaged)
        {
            SelectedStagedChange = selection;
        }
        else
        {
            SelectedUnstagedChange = selection;
        }

        OnPropertyChanged(nameof(IsClean));
    }

    private ObservableCollection<FileChangeViewModel> ListOf(bool isStaged) => isStaged ? StagedChanges : UnstagedChanges;

    // A row past the end of the shorter list falls back to its last row.
    private static FileChangeViewModel? ChangeAtRow(ObservableCollection<FileChangeViewModel> changes, int row) =>
        row < 0 ? null : changes.ElementAtOrDefault(Math.Min(row, changes.Count - 1));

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
