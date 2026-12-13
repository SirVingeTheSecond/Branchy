using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// The commit message box and its Commit command.
/// A merge that starts with an empty box fills it with the message git prepared.
/// </summary>
public sealed partial class CommitViewModel : ViewModelBase
{
    private const char CommentStart = '#';

    private readonly Repository _repository;
    private OperationInProgress _shownOperation = OperationInProgress.None;

    // The text the box got from MERGE_MSG while the user has not changed it.
    private string? _mergeMessage;

    public CommitViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        CommitCommand = CreateCommand(
            async () =>
            {
                await repository.RunAsync(GitOperation.Commit(Message));
                Message = string.Empty;
            },
            CanCommit);

        // The generated setter notifies CommitCommand and therefore runs after the command exists.
        Message = string.Empty;

        OnSnapshotChanged();
        repository.SnapshotChanged += OnSnapshotChanged;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitCommand))]
    public partial string Message { get; set; }

    /// <summary>
    /// Commits the staged changes with the message.
    /// It is disabled while a conflict is left because git refuses to commit then.
    /// </summary>
    public IAsyncRelayCommand CommitCommand { get; }

    public override void Dispose() => _repository.SnapshotChanged -= OnSnapshotChanged;

    private bool CanCommit()
    {
        var hasConflicts = _repository.Snapshot.Status.ConflictCount > 0;
        return !string.IsNullOrWhiteSpace(Message) && !hasConflicts;
    }

    // A merge that starts outside Branchy or from a pull fills the box as well.
    // An abort empties the box only while it still has the text from MERGE_MSG.
    private void OnSnapshotChanged()
    {
        var operation = _repository.Snapshot.Head.OperationInProgress;
        if (operation == OperationInProgress.Merge && _shownOperation != OperationInProgress.Merge)
        {
            _ = ReportFailuresAsync(FillMergeMessageAsync);
        }
        else if (operation != OperationInProgress.Merge && _mergeMessage is not null)
        {
            if (Message == _mergeMessage)
            {
                Message = string.Empty;
            }

            _mergeMessage = null;
        }

        _shownOperation = operation;
        CommitCommand.NotifyCanExecuteChanged();
    }

    // SourceGit fills the box from MERGE_MSG as well.
    // "commit --file=-" keeps lines that start with "#" because git edits no message.
    // The "# Conflicts:" block of MERGE_MSG would otherwise end up in the commit.
    // A message the user typed is never replaced.
    // A merge that ended while the file was read leaves the box alone.
    private async Task FillMergeMessageAsync()
    {
        var mergeMessage = await _repository.GetMergeMessageAsync();
        var isMerging = _repository.Snapshot.Head.OperationInProgress == OperationInProgress.Merge;
        if (mergeMessage is null || Message.Length > 0 || !isMerging)
        {
            return;
        }

        var lines = mergeMessage.Split('\n').Where(line => !line.StartsWith(CommentStart));
        _mergeMessage = string.Join('\n', lines).Trim();
        Message = _mergeMessage;
    }
}
