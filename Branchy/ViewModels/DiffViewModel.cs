using System.Globalization;
using Avalonia.Controls.Selection;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Shows the diff of the selected file as one row per line.
/// It stages, unstages or discards the selected lines of a working tree file and shows the file of a commit read only.
/// Selecting another file cancels the load of the one before.
/// A diff that is too large to read shows a message.
/// A diff with many lines shows a message and its lines only on request.
/// </summary>
public sealed partial class DiffViewModel : ViewModelBase
{
    /// <summary>
    /// A diff with more added and removed lines than this waits for <see cref="ShowLargeDiffCommand"/>.
    /// </summary>
    public const int MaxChangedLines = 10_000;

    /// <summary>
    /// A diff with a line longer than this waits for <see cref="ShowLargeDiffCommand"/>.
    /// </summary>
    public const int MaxLineLength = 5_000;

    // The UTF-8 decoder of GitRunner turns each invalid byte into this character.
    private const char ReplacementCharacter = '\uFFFD';

    private readonly Repository _repository;
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private readonly LatestRead _diffRead = new();
    private ShownDiff? _shown;
    private Task _latestShow = Task.CompletedTask;

    /// <param name="confirm">Shows a question and returns whether the user confirms the action.</param>
    public DiffViewModel(Repository repository, Func<Confirmation, Task<bool>> confirm, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirm = confirm;
        Lines = [];
        ShowLargeDiffCommand = new RelayCommand(() => Show(_shown! with { IsLargeDiffShown = true }));
        StageLinesCommand = CreateCommand(
            () => RunOnSelectedLinesAsync(GitOperation.StageLines),
            () => ChangeOfSelectedLines is { IsStaged: false });
        UnstageLinesCommand = CreateCommand(
            () => RunOnSelectedLinesAsync(GitOperation.UnstageLines),
            () => ChangeOfSelectedLines is { IsStaged: true });
        DiscardLinesCommand = CreateCommand(DiscardLinesAsync, () => ChangeOfSelectedLines is { IsStaged: false });
        Selection.SelectionChanged += (_, _) => NotifyLineCommands();
    }

    [ObservableProperty]
    public partial bool HasSelection { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DiffLineViewModel> Lines { get; private set; }

    /// <summary>
    /// The selected rows.
    /// The diff pane's list shares it.
    /// </summary>
    public SelectionModel<DiffLineViewModel> Selection { get; } = new() { SingleSelect = false };

    /// <summary>
    /// Why the lines are not shown, or null when they are.
    /// </summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    public partial bool IsLargeDiffHidden { get; private set; }

    /// <summary>
    /// Why the shown lines cannot be staged, or null.
    /// </summary>
    [ObservableProperty]
    public partial string? LineNote { get; private set; }

    public IRelayCommand ShowLargeDiffCommand { get; }

    public IAsyncRelayCommand StageLinesCommand { get; }

    public IAsyncRelayCommand UnstageLinesCommand { get; }

    public IAsyncRelayCommand DiscardLinesCommand { get; }

    /// <summary>
    /// The selected rows as one text in the order of the diff.
    /// </summary>
    public string SelectedText =>
        string.Join('\n', Selection.SelectedIndexes.Order().Select(index => Lines[index].Text));

    // Line operations need selected lines of the text diff of one modified or added working tree file that git decodes as UTF-8.
    // A file of a commit is read only.
    // A large diff that is not shown has no rows to select.
    // An untracked file is staged whole.
    // A deleted file has no lines on the side a line operation would change.
    // A conflicted file shows a combined diff.
    // A type change, such as a file replaced by a symbolic link, is the deletion of one file and the addition of another.
    // A staged rename would leave the deletion of its old path staged.
    // An invalid UTF-8 byte would be written back as U+FFFD.
    // Returns the change whose selected lines can be staged, unstaged or discarded, or null.
    private FileChange? ChangeOfSelectedLines =>
        HasSelection
        && _shown is { TextFile: not null, IsUtf8: true, Source: DiffSource.WorkingTreeFile { Change: { Kind: FileChangeKind.Modified or FileChangeKind.Added } change } }
        && !SelectedLines().IsEmpty
            ? change
            : null;

    /// <summary>
    /// Shows the diff of the file.
    /// No file hides the diff and keeps it.
    /// A refresh of the file list selects no file for a moment before it selects the same file again.
    /// Showing the same file again keeps the selection while its diff is unchanged.
    /// After the diff changed the first changed line at or after the first selected row is selected, as lazygit does after staging a line.
    /// </summary>
    public Task ShowAsync(DiffSource? source)
    {
        _latestShow = ReadAndShowAsync(source);
        return _latestShow;
    }

    public override void Dispose() => _diffRead.Cancel();

    private async Task ReadAndShowAsync(DiffSource? source)
    {
        HasSelection = source is not null;
        NotifyLineCommands();
        if (source is null)
        {
            _diffRead.Cancel();
            return;
        }

        try
        {
            await _diffRead.RunAsync(token => _repository.GetDiffAsync(source, token), read => ShowRead(source, read));
        }
        catch (GitException) when (_repository.IsReadAfterWritePending(RepositoryArea.Status))
        {
            // A write can remove the file while git reads its diff.
            // The write then reads the status again and the new file list selects the file again.
            // That selection reads the diff again.
            // A failure that comes after the write ended is from a read that the new read replaced.
            // The latest read drops it.
        }
        catch (Exception exception)
        {
            ErrorBanner.Report(exception);
            Show(shown: null);
        }
    }

    // A path filter makes git print one file, or two for a type change.
    // A file that changed back since the status was read has no diff.
    private void ShowRead(DiffSource source, DiffRead read)
    {
        var isSameFile = _shown?.Source == source;
        if (isSameFile && _shown!.Read == read)
        {
            return;
        }

        var firstSelectedRow = isSameFile ? Selection.SelectedIndexes.DefaultIfEmpty(-1).Min() : -1;
        var files = read.IsOverLimit ? [] : DiffParser.Parse(read.Text);
        Show(new ShownDiff(source, read, files, IsLargeDiffShown: isSameFile && _shown!.IsLargeDiffShown));
        if (firstSelectedRow >= 0)
        {
            SelectFirstChangedLineFrom(firstSelectedRow);
        }
    }

    private void Show(ShownDiff? shown)
    {
        _shown = shown;
        if (shown is { Read.IsOverLimit: true })
        {
            SetLines([]);
            Message = $"This diff is larger than {DiffRead.MaxDiffMebibytes} MiB and is not shown.";
            IsLargeDiffHidden = false;
        }
        else if (shown is { IsLargeDiffShown: false } && LargeDiffMessage(shown.Files) is { } message)
        {
            SetLines([]);
            Message = message;
            IsLargeDiffHidden = true;
        }
        else
        {
            SetLines(shown is null ? [] : [.. shown.Files.SelectMany(DiffLineViewModel.LinesOf)]);
            Message = null;
            IsLargeDiffHidden = false;
        }

        LineNote = shown is { TextFile: not null, IsUtf8: false, Source: DiffSource.WorkingTreeFile }
            ? "Lines of this file cannot be staged because it is not UTF-8."
            : null;
        NotifyLineCommands();
    }

    // A diff with many lines or a very long line makes the list slow to show and to scroll.
    private static string? LargeDiffMessage(IReadOnlyList<FileDiff> files)
    {
        var hunkLines = files.SelectMany(file => file.Hunks).SelectMany(hunk => hunk.Lines).ToList();
        var changedLines = hunkLines.Count(line => line.Kind != DiffLineKind.Context);
        if (changedLines > MaxChangedLines)
        {
            return string.Format(CultureInfo.InvariantCulture, "This diff has {0:N0} changed lines.", changedLines);
        }

        var longestLine = hunkLines.Select(line => line.Text.Length).DefaultIfEmpty(0).Max();
        return longestLine > MaxLineLength
            ? string.Format(CultureInfo.InvariantCulture, "This diff has a line of {0:N0} characters.", longestLine)
            : null;
    }

    // The list takes the selection's source from its items.
    // The source is set first so that both always agree.
    private void SetLines(IReadOnlyList<DiffLineViewModel> lines)
    {
        Selection.Source = lines;
        Lines = lines;
    }

    // When no changed line follows the row the last changed line is selected.
    private void SelectFirstChangedLineFrom(int row)
    {
        var changedRows = Enumerable.Range(0, Lines.Count).Where(index => Lines[index].Line is { Kind: not DiffLineKind.Context }).ToList();
        if (changedRows.Count > 0)
        {
            Selection.Select(changedRows.FirstOrDefault(index => index >= row, changedRows[^1]));
        }
    }

    // Only a shown text diff has rows in hunks.
    // A selected hunk header stands for every changed line of its hunk.
    private LineSelection SelectedLines() =>
        LineSelection.Of(_shown!.TextFile!, Selection.SelectedItems.Where(row => row?.HunkIndex is not null).Select(row => (row!.HunkIndex!.Value, row.LineIndex)));

    private Task RunOnSelectedLinesAsync(Func<FileChange, string, LineSelection, GitOperation> operation) =>
        RunLineOperationAsync(operation(ChangeOfSelectedLines!, _shown!.Read.Text, SelectedLines()));

    // The status read after the operation selects the file again and starts the read of its new diff.
    // The command runs until that diff is shown.
    // A key pressed meanwhile finds the command running and does nothing instead of acting on the old diff.
    private async Task RunLineOperationAsync(GitOperation operation)
    {
        await _repository.RunAsync(operation);
        await _latestShow;
    }

    // The file and the lines are read before the question because a refresh can change them while the user decides.
    private async Task DiscardLinesAsync()
    {
        var change = ChangeOfSelectedLines!;
        var text = _shown!.Read.Text;
        var selection = SelectedLines();
        if (await _confirm(new Confirmation($"Discard the selected lines of {change.Path}?", "Discard")))
        {
            await RunLineOperationAsync(GitOperation.DiscardLines(change, text, selection));
        }
    }

    private void NotifyLineCommands()
    {
        StageLinesCommand.NotifyCanExecuteChanged();
        UnstageLinesCommand.NotifyCanExecuteChanged();
        DiscardLinesCommand.NotifyCanExecuteChanged();
    }

    /// <param name="Files">The parsed files of the diff, none for a read over the limit and for a file without a diff.</param>
    /// <param name="IsLargeDiffShown">Whether the user asked to see a large diff.</param>
    private sealed record ShownDiff(DiffSource Source, DiffRead Read, IReadOnlyList<FileDiff> Files, bool IsLargeDiffShown)
    {
        /// <summary>
        /// The one text file that line operations change, or null when the diff is not one text file.
        /// </summary>
        public FileDiff? TextFile { get; } = Files is [{ Kind: FileDiffKind.Text } file] ? file : null;

        // Computed once because the line commands ask on every change of the selection.
        public bool IsUtf8 { get; } = !Read.Text.Contains(ReplacementCharacter);
    }
}
