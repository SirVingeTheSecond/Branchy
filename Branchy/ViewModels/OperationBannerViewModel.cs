using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// The band that shows the operation git stopped halfway and how many conflicts are left, with Abort and Continue.
/// SourceGit shows one such banner for every operation.
/// </summary>
public sealed class OperationBannerViewModel : ViewModelBase
{
    private const string AbortAction = "Abort";
    private const string ResolveConflictsFirst = "Resolve the conflicts first.";

    private readonly Repository _repository;
    private readonly CommitViewModel _commit;
    private readonly Func<Confirmation, Task<bool>> _confirm;

    /// <param name="commit">The commit message box whose Commit concludes a merge.</param>
    /// <param name="confirm">Shows a question and returns whether the user confirms its action.</param>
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
        AbortCommand = CreateCommand(AbortAsync, () => IsVisible);
        ContinueCommand = CreateCommand(ContinueAsync, CanContinue);

        repository.SnapshotChanged += OnSnapshotChanged;
        commit.CommitCommand.CanExecuteChanged += OnCommitCanExecuteChanged;
    }

    public bool IsVisible => Operation != OperationInProgress.None;

    /// <summary>
    /// The operation and the conflicts left, such as "Merging feature into main: 2 conflicts" or "Cherry-picking: no conflicts".
    /// Empty when no operation is in progress.
    /// </summary>
    public string Text
    {
        get
        {
            var head = _repository.Snapshot.Head;
            var name = OperationInProgressNames.Of(head.OperationInProgress);
            var subject = head.OperationInProgress switch
            {
                OperationInProgress.None => string.Empty,
                OperationInProgress.Merge => $" {head.MergeSourceName} into {head.CurrentName}",
                OperationInProgress.Rebase when head.BranchName is { } rebased => $" {rebased}",
                _ => string.Empty
            };
            return IsVisible ? $"{name}{subject}: {ConflictCountText}" : string.Empty;
        }
    }

    /// <summary>
    /// Why Continue is disabled, or null when it is not disabled for conflicts.
    /// </summary>
    public string? ContinueToolTip => HasConflicts ? ResolveConflictsFirst : null;

    /// <summary>
    /// Asks and then ends the operation and returns to the state before it.
    /// </summary>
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
        var question = $"Abort the {OperationNoun(operation)}? The conflicts resolved so far are lost.";
        if (await _confirm(new Confirmation(question, AbortAction)))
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

    private static string OperationNoun(OperationInProgress operation) => operation switch
    {
        OperationInProgress.Merge => "merge",
        OperationInProgress.Rebase => "rebase",
        OperationInProgress.CherryPick => "cherry-pick",
        OperationInProgress.Revert => "revert",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "No operation is in progress.")
    };

    private void OnSnapshotChanged()
    {
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(ContinueToolTip));
        AbortCommand.NotifyCanExecuteChanged();
        ContinueCommand.NotifyCanExecuteChanged();
    }

    private void OnCommitCanExecuteChanged(object? sender, EventArgs args) => ContinueCommand.NotifyCanExecuteChanged();
}
