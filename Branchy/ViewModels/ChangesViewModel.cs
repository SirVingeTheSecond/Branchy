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
    private readonly Func<string, Task<bool>> _confirmDiscard;
    private FileChangeViewModel? _selectedStagedChange;
    private FileChangeViewModel? _selectedUnstagedChange;

    /// <param name="confirmDiscard">Shows a question and returns whether the user confirms the discard.</param>
    public ChangesViewModel(Repository repository, Func<string, Task<bool>> confirmDiscard, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirmDiscard = confirmDiscard;
        StageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Stage(_selectedUnstagedChange!.Change)), () => _selectedUnstagedChange is not null);
        UnstageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Unstage(_selectedStagedChange!.Change)), () => _selectedStagedChange is not null);
        DiscardCommand = CreateCommand(DiscardAsync, () => _selectedUnstagedChange is not null);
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

    public bool IsClean => StagedCount == 0 && UnstagedCount == 0;

    public IAsyncRelayCommand StageCommand { get; }

    public IAsyncRelayCommand UnstageCommand { get; }

    public IAsyncRelayCommand DiscardCommand { get; }

    public IAsyncRelayCommand StageAllCommand { get; }

    public IAsyncRelayCommand UnstageAllCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= Update;

    // The change is read before the question because a refresh can change the selection while the user decides.
    private async Task DiscardAsync()
    {
        var change = _selectedUnstagedChange!.Change;
        if (await _confirmDiscard(DiscardQuestion(change)))
        {
            await _repository.RunAsync(GitOperation.Discard(change));
        }
    }

    private static string DiscardQuestion(FileChange change) => change.Kind == FileChangeKind.Untracked
        ? $"Delete the untracked file {change.Path}? Git has no copy of it and it cannot be restored."
        : $"Discard the unstaged changes to {change.Path}? They cannot be restored.";

    /// <summary>
    /// Replaces the lists and keeps the selection in its list.
    /// The selected file stays selected while it is still in that list.
    /// A file that left the list passes the selection to the file now at its row.
    /// </summary>
    private void Update()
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

        OnPropertyChanged(nameof(StagedCount));
        OnPropertyChanged(nameof(UnstagedCount));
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
