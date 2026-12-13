using System.Globalization;
using Avalonia.Controls.Selection;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

/// <summary>
/// Shows the diff of the selected file as one row per line.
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

    private readonly Repository _repository;
    private readonly LatestRead _diffRead = new();
    private IReadOnlyList<FileDiff> _files = [];

    public DiffViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        Lines = [];
        ShowLargeDiffCommand = new RelayCommand(() => ShowLines(_files));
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

    public IRelayCommand ShowLargeDiffCommand { get; }

    /// <summary>
    /// The selected rows as one text in the order of the diff.
    /// </summary>
    public string SelectedText =>
        string.Join('\n', Selection.SelectedIndexes.Order().Select(index => Lines[index].Text));

    public async Task ShowAsync(FileChangeViewModel? change)
    {
        HasSelection = change is not null;
        if (change is null)
        {
            _diffRead.Cancel();
            Show(read: null);
            return;
        }

        try
        {
            await _diffRead.RunAsync(token => _repository.GetDiffAsync(change.Change, token), Show);
        }
        catch (Exception exception)
        {
            ErrorBanner.Report(exception);
            Show(read: null);
        }
    }

    public override void Dispose() => _diffRead.Cancel();

    // A path filter makes git print one file, or two for a type change.
    // A file that changed back since the status was read has no diff.
    private void Show(DiffRead? read)
    {
        _files = read is { IsOverLimit: false } ? DiffParser.Parse(read.Text) : [];
        if (read is { IsOverLimit: true })
        {
            SetLines([]);
            Message = $"This diff is larger than {DiffRead.MaxDiffMebibytes} MiB and is not shown.";
            IsLargeDiffHidden = false;
        }
        else if (LargeDiffMessage(_files) is { } message)
        {
            SetLines([]);
            Message = message;
            IsLargeDiffHidden = true;
        }
        else
        {
            ShowLines(_files);
        }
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

    private void ShowLines(IReadOnlyList<FileDiff> files)
    {
        SetLines([.. files.SelectMany(DiffLineViewModel.LinesOf)]);
        Message = null;
        IsLargeDiffHidden = false;
    }

    // The list takes the selection's source from its items.
    // The source is set first so that both always agree.
    private void SetLines(IReadOnlyList<DiffLineViewModel> lines)
    {
        Selection.Source = lines;
        Lines = lines;
    }
}
