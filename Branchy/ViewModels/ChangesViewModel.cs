using System.Collections.ObjectModel;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Lists the conflicted, the staged and the unstaged changes in three sections.
/// A file changed in both the index and the working tree is in both of those.
/// A conflicted file is only in the conflicts.
/// At most one file is selected across the sections.
/// </summary>
public partial class ChangesViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private readonly LatestRead _mergeToolRead = new();
    private bool _hasMergeTool;

    public ChangesViewModel(Repository repository, Func<Confirmation, Task<bool>> confirm, Func<string, Task> openFile, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirm = confirm;
        StageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Stage(SelectedUnstagedChange!.Change)), () => SelectedUnstagedChange is not null);
        UnstageCommand = CreateCommand(() => repository.RunAsync(GitOperation.Unstage(SelectedStagedChange!.Change)), () => SelectedStagedChange is not null);
        DiscardCommand = CreateCommand(DiscardAsync, () => SelectedUnstagedChange is not null);
        StageAllCommand = CreateCommand(() => repository.RunAsync(GitOperation.StageAll), () => !HasConflicts);
        UnstageAllCommand = CreateCommand(() => repository.RunAsync(GitOperation.UnstageAll));
        TakeOursCommand = CreateCommand(() => TakeSideAsync(ConflictSide.Ours), () => SelectedConflictedChange is not null);
        TakeTheirsCommand = CreateCommand(() => TakeSideAsync(ConflictSide.Theirs), () => SelectedConflictedChange is not null);
        MarkResolvedCommand = CreateCommand(MarkResolvedAsync, () => SelectedConflictedChange is not null);
        OpenFileCommand = CreateCommand(
            () => openFile(Path.Combine(repository.Path, SelectedConflictedChange!.Path)),
            HasConflictedFileToOpen);
        OpenInMergeToolCommand = CreateCommand(
            () => repository.RunAsync(GitOperation.ResolveInMergeTool(SelectedConflictedChange!.Change)),
            CanOpenInMergeTool);

        Update();
        repository.SnapshotChanged += Update;
    }

    public ObservableCollection<FileChangeViewModel> ConflictedChanges { get; } = [];

    public ObservableCollection<FileChangeViewModel> StagedChanges { get; } = [];

    public ObservableCollection<FileChangeViewModel> UnstagedChanges { get; } = [];

    public FileChangeViewModel? SelectedConflictedChange
    {
        get => SelectedIn(ChangeSection.Conflicted);
        set => Select(ChangeSection.Conflicted, value);
    }

    public FileChangeViewModel? SelectedStagedChange
    {
        get => SelectedIn(ChangeSection.Staged);
        set => Select(ChangeSection.Staged, value);
    }

    public FileChangeViewModel? SelectedUnstagedChange
    {
        get => SelectedIn(ChangeSection.Unstaged);
        set => Select(ChangeSection.Unstaged, value);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedConflictedChange), nameof(SelectedStagedChange), nameof(SelectedUnstagedChange))]
    [NotifyCanExecuteChangedFor(
        nameof(StageCommand),
        nameof(UnstageCommand),
        nameof(DiscardCommand),
        nameof(TakeOursCommand),
        nameof(TakeTheirsCommand),
        nameof(MarkResolvedCommand),
        nameof(OpenFileCommand),
        nameof(OpenInMergeToolCommand))]
    public partial FileChangeViewModel? SelectedChange { get; private set; }

    public bool HasConflicts => ConflictedChanges.Count > 0;

    public bool IsClean => ConflictedChanges.Count == 0 && StagedChanges.Count == 0 && UnstagedChanges.Count == 0;

    public IAsyncRelayCommand StageCommand { get; }

    public IAsyncRelayCommand UnstageCommand { get; }

    public IAsyncRelayCommand DiscardCommand { get; }

    public IAsyncRelayCommand StageAllCommand { get; }

    public IAsyncRelayCommand UnstageAllCommand { get; }

    public IAsyncRelayCommand TakeOursCommand { get; }

    public IAsyncRelayCommand TakeTheirsCommand { get; }

    /// <summary>
    /// Stages the selected conflicted file.
    /// It asks first when the file still has conflict markers.
    /// </summary>
    public IAsyncRelayCommand MarkResolvedCommand { get; }

    public IAsyncRelayCommand OpenFileCommand { get; }

    /// <summary>
    /// Runs the merge tool that merge.tool names on the selected conflicted file.
    /// Git stages the file when the tool reports success.
    /// </summary>
    public IAsyncRelayCommand OpenInMergeToolCommand { get; }

    public string TakeOursToolTip => KeepVersionText(ConflictSide.Ours);

    public string TakeTheirsToolTip => KeepVersionText(ConflictSide.Theirs);

    public override void Dispose()
    {
        _repository.SnapshotChanged -= Update;
        _mergeToolRead.Cancel();
    }

    // The change is read before the question because a refresh can change the selection while the user decides.
    private async Task DiscardAsync()
    {
        var change = SelectedUnstagedChange!.Change;
        if (await _confirm(new Confirmation(DiscardQuestion(change), "Discard")))
        {
            await _repository.RunAsync(GitOperation.Discard(change));
        }
    }

    // Without merge.tool git guesses a tool and can start one such as vimdiff that waits for a terminal Branchy does not have.
    // A merge tool shows two versions and git asks on standard input for a conflict with one side only.
    private bool CanOpenInMergeTool() =>
        _hasMergeTool && SelectedConflictedChange?.Change.Conflict is { } conflict && ConflictSides.Of(conflict) is { HasOurs: true, HasTheirs: true };

    // The setting is read again after every change of the snapshot while a conflict is listed.
    // A user who sets merge.tool in a terminal sees the command enabled after the next refresh.
    private Task ReadMergeToolAsync() => ReportFailuresAsync(() => _mergeToolRead.RunAsync(
        _repository.GetMergeToolAsync,
        mergeTool =>
        {
            _hasMergeTool = mergeTool is not null;
            OpenInMergeToolCommand.NotifyCanExecuteChanged();
        }));

    // A path that both sides deleted has no file in the working tree.
    private bool HasConflictedFileToOpen() =>
        SelectedConflictedChange?.Change.Conflict is { } conflict && conflict != ConflictKind.BothDeleted;

    private Task TakeSideAsync(ConflictSide side) =>
        _repository.RunAsync(GitOperation.TakeSide(SelectedConflictedChange!.Change, side));

    // Marking a file resolved stages it the way Stage does.
    // The change is read before the question because a refresh can change the selection while the user decides.
    private async Task MarkResolvedAsync()
    {
        var change = SelectedConflictedChange!.Change;
        var hasMarkers = await ConflictMarkers.AreInFileAsync(Path.Combine(_repository.Path, change.Path));
        var question = new Confirmation($"{change.Path} still contains conflict markers. Mark it resolved anyway?", "Mark resolved");
        if (!hasMarkers || await _confirm(question))
        {
            await _repository.RunAsync(GitOperation.Stage(change));
        }
    }

    private string KeepVersionText(ConflictSide side) => $"Keep the version of {VersionOwner(_repository.Snapshot.Head, side)}";

    // Git's ours is the side of HEAD.
    // During a rebase HEAD is the branch being rebased onto and theirs is the commit being replayed.
    // Conflicts without an operation come from a stash that applied with conflicts.
    private static string VersionOwner(RepositoryHead head, ConflictSide side)
    {
        if (head.OperationInProgress == OperationInProgress.Rebase)
        {
            return side == ConflictSide.Ours ? "the branch being rebased onto" : "the commit being replayed";
        }

        if (side == ConflictSide.Ours)
        {
            return head.CurrentName;
        }

        return head.OperationInProgress switch
        {
            OperationInProgress.Merge => head.MergeSourceName ?? throw new InvalidOperationException("A merge in progress has no merge source."),
            OperationInProgress.CherryPick => "the picked commit",
            OperationInProgress.Revert => "the reverted commit",
            OperationInProgress.None => "the stash",
            var operation => throw new ArgumentOutOfRangeException(nameof(head), operation, "Unknown operation in progress.")
        };
    }

    private static string DiscardQuestion(FileChange change) => change.Kind == FileChangeKind.Untracked
        ? $"Delete the untracked file {change.Path}? Git has no copy of it and it cannot be restored."
        : $"Discard the unstaged changes to {change.Path}? They cannot be restored.";

    // Replaces the lists and keeps the selection in its list.
    // The selected file stays selected while it is still in that list.
    // A file that left the list passes the selection to the file now at its row.
    // Without a selection the first conflicted file is selected.
    private void Update()
    {
        var status = _repository.Snapshot.Status;
        var selectedPath = SelectedChange?.Path;
        var selectedSection = SelectedChange is { } selected ? SectionOf(selected.Change) : (ChangeSection?)null;
        var selectedRow = selectedSection is { } section ? ListOf(section).IndexOf(SelectedChange!) : -1;

        ConflictedChanges.Clear();
        StagedChanges.Clear();
        UnstagedChanges.Clear();
        foreach (var change in status.Changes)
        {
            ListOf(SectionOf(change)).Add(new FileChangeViewModel(change));
        }

        var selection = selectedSection is { } kept
            ? ListOf(kept).FirstOrDefault(change => change.Path == selectedPath) ?? ChangeAtRow(ListOf(kept), selectedRow)
            : null;
        SelectedChange = selection ?? ConflictedChanges.FirstOrDefault();

        OnPropertyChanged(nameof(HasConflicts));
        OnPropertyChanged(nameof(IsClean));
        OnPropertyChanged(nameof(TakeOursToolTip));
        OnPropertyChanged(nameof(TakeTheirsToolTip));
        StageAllCommand.NotifyCanExecuteChanged();
        if (HasConflicts)
        {
            _ = ReadMergeToolAsync();
        }
    }

    private static ChangeSection SectionOf(FileChange change)
    {
        if (change.Conflict is not null)
        {
            return ChangeSection.Conflicted;
        }

        return change.IsStaged ? ChangeSection.Staged : ChangeSection.Unstaged;
    }

    private ObservableCollection<FileChangeViewModel> ListOf(ChangeSection section) => section switch
    {
        ChangeSection.Conflicted => ConflictedChanges,
        ChangeSection.Staged => StagedChanges,
        ChangeSection.Unstaged => UnstagedChanges,
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Unknown change section.")
    };

    // A row past the end of the shorter list falls back to its last row.
    private static FileChangeViewModel? ChangeAtRow(ObservableCollection<FileChangeViewModel> changes, int row) =>
        row < 0 ? null : changes.ElementAtOrDefault(Math.Min(row, changes.Count - 1));

    private FileChangeViewModel? SelectedIn(ChangeSection section) =>
        SelectedChange is { } selected && SectionOf(selected.Change) == section ? selected : null;

    // Selecting a file in one section clears the selection in the others.
    // A list that clears its own selection leaves a selection in another list alone.
    private void Select(ChangeSection section, FileChangeViewModel? value)
    {
        if (value is not null || SelectedIn(section) is not null)
        {
            SelectedChange = value;
        }
    }

    private enum ChangeSection
    {
        Conflicted,
        Staged,
        Unstaged
    }
}
