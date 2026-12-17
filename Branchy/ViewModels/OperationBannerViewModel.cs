using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// The band that shows the operation git stopped halfway and how many conflicts are left, with Abort and Continue.
/// SourceGit shows one such banner for every operation.
/// </summary>
public class OperationBannerViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly CommitViewModel _commit;
    private readonly Func<Confirmation, Task<bool>> _confirm;

    public OperationBannerViewModel(
        Repository repository,
        CommitViewModel commit,
        Func<Confirmation, Task<bool>> confirm,
        ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _commit = commit;
        _confirm = confirm;
        AbortCommand = CreateCommand(AbortAsync, () => HasOperation);
        ContinueCommand = CreateCommand(ContinueAsync, CanContinue);

        repository.SnapshotChanged += OnSnapshotChanged;
        commit.CommitCommand.CanExecuteChanged += OnCommitCanExecuteChanged;
    }

    public bool HasOperation => Operation != OperationInProgress.None;

    /// <summary>
    /// The operation and the conflicts left, such as "Merging feature into main: 2 conflicts" or "Cherry-picking: no conflicts".
    /// </summary>
    public string Text
    {
        get
        {
            if (!HasOperation)
            {
                return string.Empty;
            }

            var head = _repository.Snapshot.Head;
            var subject = head.OperationInProgress switch
            {
                OperationInProgress.Merge => $" {head.MergeSourceName} into {head.CurrentName}",
                OperationInProgress.Rebase when head.BranchName is { } rebased => $" {rebased}",
                _ => string.Empty
            };
            return $"{OperationInProgressNames.GerundOf(head.OperationInProgress)}{subject}: {ConflictCountText}";
        }
    }

    public string? ContinueToolTip => HasConflicts ? "Resolve the conflicts first." : null;

    public IAsyncRelayCommand AbortCommand { get; }

    /// <summary>
    /// Commits a merge with the message box, or continues a rebase, cherry-pick or revert with git's prepared message.
    /// </summary>
    public IAsyncRelayCommand ContinueCommand { get; }

    private OperationInProgress Operation => _repository.Snapshot.Head.OperationInProgress;

    private int ConflictCount => _repository.Snapshot.Status.ConflictCount;

    private bool HasConflicts => ConflictCount > 0;

    private string ConflictCountText => ConflictCount switch
    {
        0 => "no conflicts",
        1 => "1 conflict",
        var count => $"{count} conflicts"
    };

    public override void Dispose()
    {
        _repository.SnapshotChanged -= OnSnapshotChanged;
        _commit.CommitCommand.CanExecuteChanged -= OnCommitCanExecuteChanged;
    }

    // The operation is read before the question because a refresh can end it while the user decides.
    private async Task AbortAsync()
    {
        var operation = Operation;
        var question = $"Abort the {OperationInProgressNames.NounOf(operation)}? The conflicts resolved so far are lost.";
        if (await _confirm(new Confirmation(question, "Abort")))
        {
            await _repository.RunAsync(GitOperation.Abort(operation));
        }
    }

    // A merge has one way to conclude and that is the Commit of the message box.
    private Task ContinueAsync() => Operation == OperationInProgress.Merge
        ? _commit.CommitCommand.ExecuteAsync(null)
        : _repository.RunAsync(GitOperation.Continue(Operation));

    private bool CanContinue() => Operation switch
    {
        OperationInProgress.None => false,
        OperationInProgress.Merge => _commit.CommitCommand.CanExecute(null),
        _ => !HasConflicts
    };

    private void OnSnapshotChanged()
    {
        OnPropertyChanged(nameof(HasOperation));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(ContinueToolTip));
        AbortCommand.NotifyCanExecuteChanged();
        ContinueCommand.NotifyCanExecuteChanged();
    }

    private void OnCommitCanExecuteChanged(object? sender, EventArgs args) => ContinueCommand.NotifyCanExecuteChanged();
}
