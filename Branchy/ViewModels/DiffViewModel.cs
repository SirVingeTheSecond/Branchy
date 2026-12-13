using System.Globalization;
using Avalonia.Controls.Selection;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Branchy.ViewModels;

public partial class DiffViewModel : ViewModelBase
{
    public const int MaxChangedLines = 10_000;

    public const int MaxLineLength = 5_000;

    private readonly Repository _repository;
    private readonly LatestRead _diffRead = new();
    private IReadOnlyList<FileDiff> _files = [];

    public DiffViewModel(Repository repository, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        Rows = [];
        ShowLargeDiffCommand = new RelayCommand(() => ShowLines(_files));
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

    public IRelayCommand ShowLargeDiffCommand { get; }

    public string SelectedText =>
        string.Join('\n', Selection.SelectedIndexes.Order().Select(index => Rows[index].Text));

    public async Task ShowAsync(FileChangeViewModel? change)
    {
        HasFile = change is not null;
        if (change is null)
        {
            _diffRead.Cancel();
            Show(output: null);
            return;
        }

        try
        {
            await _diffRead.RunAsync(token => _repository.GetDiffAsync(change.Change, token), Show);
        }
        catch (Exception exception)
        {
            ErrorBanner.Report(exception);
            Show(output: null);
        }
    }

    public override void Dispose() => _diffRead.Cancel();

    // A path filter makes git print one file, or two for a type change.
    // A file that changed back since the status was read has no diff.
    private void Show(DiffOutput? output)
    {
        _files = output is { IsOverLimit: false } ? DiffParser.Parse(output.Text) : [];
        if (output is { IsOverLimit: true })
        {
            SetRows([]);
            NotShownReason = $"This diff is larger than {DiffOutput.MaxDiffMebibytes} MiB and is not shown.";
            CanShowLargeDiff = false;
        }
        else if (LargeDiffMessage(_files) is { } message)
        {
            SetRows([]);
            NotShownReason = message;
            CanShowLargeDiff = true;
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
        SetRows([.. files.SelectMany(DiffRowViewModel.RowsOf)]);
        NotShownReason = null;
        CanShowLargeDiff = false;
    }

    // The list takes the selection's source from its items.
    // The source is set first so that both always agree.
    private void SetRows(IReadOnlyList<DiffRowViewModel> rows)
    {
        Selection.Source = rows;
        Rows = rows;
    }
}
