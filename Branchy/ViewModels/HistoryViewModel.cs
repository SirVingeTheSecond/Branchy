using System.Diagnostics.CodeAnalysis;
using Avalonia.Collections;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

/// <summary>
/// Lists the commits of every branch, remote branch and tag with their graph, each after all its children.
/// A load starts when the repository opens and whenever HEAD or a branch moves.
/// A load runs one git log and shows its commits in the pages of <see cref="CommitPager"/> as they arrive.
/// A newer load stops the one before and drops its pages.
/// A load that fails keeps the rows it showed and reports the failure.
/// </summary>
/// <remarks>
/// Every member runs on the UI thread.
/// Git's output is parsed and laid out on the thread pool and only finished rows are posted to the UI thread.
/// </remarks>
public sealed partial class HistoryViewModel : ViewModelBase
{
    private readonly Repository _repository;
    private readonly TimeProvider _time;
    private readonly LatestRead _logRead = new();
    private HistoryLoad _load;
    private bool _isDisposed;

    public HistoryViewModel(Repository repository, TimeProvider time, ErrorBannerViewModel errorBanner)
        : base(errorBanner)
    {
        _repository = repository;
        _time = time;
        Rows = [];
        repository.SnapshotChanged += OnSnapshotChanged;
        Load();
    }

    [ObservableProperty]
    public partial AvaloniaList<HistoryRowViewModel> Rows { get; private set; }

    [ObservableProperty]
    public partial HistoryRowViewModel? SelectedRow { get; set; }

    /// <summary>
    /// The lanes of the widest row shown.
    /// </summary>
    [ObservableProperty]
    public partial int LaneCount { get; private set; }

    /// <summary>
    /// Whether the last load ended without a commit.
    /// </summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>
    /// The newest load, for a caller that waits for the history to be shown.
    /// </summary>
    internal Task LatestLoad { get; private set; } = Task.CompletedTask;

    // A page that git's reader posted before the cancellation still arrives and is dropped.
    public override void Dispose()
    {
        _isDisposed = true;
        _repository.SnapshotChanged -= OnSnapshotChanged;
        _logRead.Cancel();
    }

    // A status change alone, such as a staged file, moves no commit.
    // The lists of branches are new objects after every read and are therefore compared by their items.
    private void OnSnapshotChanged()
    {
        var snapshot = _repository.Snapshot;
        if (snapshot.Head != _load.Head || !snapshot.Branches.SequenceEqual(_load.Branches))
        {
            Load();
        }
    }

    [MemberNotNull(nameof(_load))]
    private void Load()
    {
        var snapshot = _repository.Snapshot;
        var load = new HistoryLoad(snapshot.Head, snapshot.Branches);
        _load = load;
        LatestLoad = ReportFailuresAsync(() => ReadLogAsync(load));
    }

    // Git's reader calls the pager on the thread pool, and each page is laid out there before it is posted.
    // The last page is laid out on the thread pool too.
    // The end of the load comes back to the UI thread after every page posted before it.
    // A load that fails ends with the rows it published.
    private Task ReadLogAsync(HistoryLoad load)
    {
        var context = SynchronizationContext.Current;
        return _logRead.RunAsync(
            async cancellationToken =>
            {
                var pager = new CommitPager(_time, page => PostLaidOut(context, load, page));
                try
                {
                    await _repository.ReadLogAsync(load.Head.CommitId, pager.Add, cancellationToken);
                    await Task.Run(pager.Finish, cancellationToken);
                }
                finally
                {
                    End(load);
                }

                return load;
            },
            _ => { });
    }

    private void PostLaidOut(SynchronizationContext? context, HistoryLoad load, IReadOnlyList<Commit> page)
    {
        var rows = load.LayOut(page);
        context.PostOrRun(() => Show(load, rows));
    }

    // A newer load or the end of the view model can come before a page that was already posted.
    // Such a page is dropped here.
    // The rows of the last load stay until the first page of the new one replaces them.
    private void Show(HistoryLoad load, IReadOnlyList<HistoryRowViewModel> rows)
    {
        if (_isDisposed || load != _load)
        {
            return;
        }

        load.Append(rows);
        LaneCount = load.LaneCount;
        Rows = load.Rows;
        IsEmpty = false;
    }

    private void End(HistoryLoad load)
    {
        if (_isDisposed || load != _load)
        {
            return;
        }

        Rows = load.Rows;
        IsEmpty = load.Rows.Count == 0;
    }

    /// <summary>
    /// One load of the history, the head and branches it was started for, and its layout so far.
    /// </summary>
    /// <remarks>
    /// The graph is used by one thread at a time: the UI thread that creates the load, then the thread pool that lays out its pages.
    /// The rows and the lane count belong to the UI thread.
    /// </remarks>
    private sealed class HistoryLoad(RepositoryHead head, IReadOnlyList<Branch> branches)
    {
        private readonly CommitGraph _graph = new(head.CommitId);

        public RepositoryHead Head { get; } = head;

        public IReadOnlyList<Branch> Branches { get; } = branches;

        public AvaloniaList<HistoryRowViewModel> Rows { get; } = [];

        /// <summary>
        /// The lanes of the widest row.
        /// </summary>
        public int LaneCount { get; private set; }

        /// <summary>
        /// Lays out the next commits below the rows laid out before.
        /// </summary>
        public List<HistoryRowViewModel> LayOut(IReadOnlyList<Commit> commits) =>
            [.. commits.Select(commit => new HistoryRowViewModel(commit, _graph.Add(commit)))];

        public void Append(IReadOnlyList<HistoryRowViewModel> rows)
        {
            LaneCount = rows.Select(row => row.Graph.LaneCount).Append(LaneCount).Max();
            Rows.AddRange(rows);
        }
    }
}
