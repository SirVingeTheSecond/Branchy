using System.Globalization;
using Avalonia.Controls.Selection;
using Branchy.Git;
using Branchy.Git.Parsing;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class DiffViewModel : ViewModelBase
{
    public const int MaxChangedLines = 10_000;

    private const int MaxLineLength = 5_000;

    // The UTF-8 decoder of GitRunner turns each invalid byte into this character.
    private const char ReplacementCharacter = '\uFFFD';

    private readonly Repository _repository;
    private readonly Func<Confirmation, Task<bool>> _confirm;
    private readonly LatestRead _diffRead = new();
    private ShownDiff? _shown;
    private Task _latestShow = Task.CompletedTask;

    public DiffViewModel(Repository repository, Func<Confirmation, Task<bool>> confirm, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _confirm = confirm;
        Rows = [];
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
    public partial bool HasFile { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DiffRowViewModel> Rows { get; private set; }

    public SelectionModel<DiffRowViewModel> Selection { get; } = new() { SingleSelect = false };

    [ObservableProperty]
    public partial string? NotShownReason { get; private set; }

    [ObservableProperty]
    public partial bool CanShowLargeDiff { get; private set; }

    [ObservableProperty]
    public partial string? LineNote { get; private set; }

    public IRelayCommand ShowLargeDiffCommand { get; }

    public IAsyncRelayCommand StageLinesCommand { get; }

    public IAsyncRelayCommand UnstageLinesCommand { get; }

    public IAsyncRelayCommand DiscardLinesCommand { get; }

    public string SelectedText =>
        string.Join('\n', Selection.SelectedIndexes.Order().Select(index => Rows[index].Text));

    // Line operations need the text diff of one modified or added working tree file that git decodes as UTF-8.
    // A deleted file has no lines on the side a line operation would change.
    // A type change, such as a file replaced by a symbolic link, is the deletion of one file and the addition of another.
    // A staged rename would leave the deletion of its old path staged.
    // An invalid UTF-8 byte would be written back as U+FFFD.
    private FileChange? ChangeOfSelectedLines =>
        HasFile
        && _shown is { TextFile: not null, IsUtf8: true, Source: DiffSource.WorkingTreeFile { Change: { Kind: FileChangeKind.Modified or FileChangeKind.Added, Conflict: null } change } }
        && !SelectedLines().IsEmpty
            ? change
            : null;

    // No file keeps the diff because a refresh of the file list selects no file for a moment before it selects the same file again.
    // After the diff changed the first changed line at or after the first selected row is selected, as lazygit does after staging a line.
    public Task ShowAsync(DiffSource? source)
    {
        _latestShow = ReadAndShowAsync(source);
        return _latestShow;
    }

    public override void Dispose() => _diffRead.Cancel();

    private async Task ReadAndShowAsync(DiffSource? source)
    {
        HasFile = source is not null;
        NotifyLineCommands();
        if (source is null)
        {
            _diffRead.Cancel();
            return;
        }

        // Git has no diff of a folder.
        if (source is DiffSource.WorkingTreeFile { Change.IsNestedWorkingTree: true })
        {
            _diffRead.Cancel();
            Show(shown: null);
            NotShownReason = "This folder is a working tree of its own.";
            return;
        }

        try
        {
            await _diffRead.RunAsync(token => _repository.GetDiffAsync(source, token), output => ShowOutput(source, output));
        }
        catch (GitException) when (_repository.IsRereadPending(RepositoryAreas.Status))
        {
            // A write can remove the file while git reads its diff.
            // The status read after the write selects the file again and that selection reads the diff again.
            // A failure that comes after the write ended is from a read that a newer read replaced.
        }
        catch (Exception exception)
        {
            ErrorBanner.Report(exception);
            Show(shown: null);
        }
    }

    // A path filter makes git print one file, or two for a type change.
    // A file that changed back since the status was read has no diff.
    private void ShowOutput(DiffSource source, DiffOutput output)
    {
        var isSameFile = _shown?.Source == source;
        if (isSameFile && _shown!.Output == output)
        {
            return;
        }

        var firstSelectedRow = isSameFile ? Selection.SelectedIndexes.DefaultIfEmpty(-1).Min() : -1;
        var files = output.IsOverLimit ? [] : DiffParser.Parse(output.Text);
        Show(new ShownDiff(source, output, files, IsLargeDiffShown: isSameFile && _shown!.IsLargeDiffShown));
        if (firstSelectedRow >= 0)
        {
            SelectFirstChangedLineFrom(firstSelectedRow);
        }
    }

    private void Show(ShownDiff? shown)
    {
        _shown = shown;
        if (shown is { Output.IsOverLimit: true })
        {
            SetRows([]);
            NotShownReason = $"This diff is larger than {DiffOutput.MaxDiffMebibytes} MiB and is not shown.";
            CanShowLargeDiff = false;
        }
        else if (shown is { IsLargeDiffShown: false } && LargeDiffMessage(shown.Files) is { } message)
        {
            SetRows([]);
            NotShownReason = message;
            CanShowLargeDiff = true;
        }
        else
        {
            SetRows(shown is null ? [] : [.. shown.Files.SelectMany(DiffRowViewModel.RowsOf)]);
            NotShownReason = null;
            CanShowLargeDiff = false;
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
    private void SetRows(IReadOnlyList<DiffRowViewModel> rows)
    {
        Selection.Source = rows;
        Rows = rows;
    }

    private void SelectFirstChangedLineFrom(int row)
    {
        var changedRows = Enumerable.Range(0, Rows.Count).Where(index => Rows[index].Line is { Kind: not DiffLineKind.Context }).ToList();
        if (changedRows.Count > 0)
        {
            Selection.Select(changedRows.FirstOrDefault(index => index >= row, changedRows[^1]));
        }
    }

    private LineSelection SelectedLines() =>
        LineSelection.Of(_shown!.TextFile!, Selection.SelectedItems.Where(row => row?.HunkIndex is not null).Select(row => (row!.HunkIndex!.Value, row.LineIndex)));

    private Task RunOnSelectedLinesAsync(Func<FileChange, string, LineSelection, GitOperation> operation) =>
        RunLineOperationAsync(operation(ChangeOfSelectedLines!, _shown!.Output.Text, SelectedLines()));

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
        var text = _shown!.Output.Text;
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

    private record ShownDiff(DiffSource Source, DiffOutput Output, IReadOnlyList<FileDiff> Files, bool IsLargeDiffShown)
    {
        public FileDiff? TextFile { get; } = Files is [{ Kind: FileDiffKind.Text } file] ? file : null;

        // Computed once because the line commands ask on every change of the selection.
        public bool IsUtf8 { get; } = !Output.Text.Contains(ReplacementCharacter);
    }
}
