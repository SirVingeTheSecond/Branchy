using System.Diagnostics.CodeAnalysis;
using Avalonia.Collections;
using Branchy.Models;
using Branchy.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Branchy.ViewModels;

// Every member runs on the UI thread.
// Git's output is parsed and laid out on the thread pool and only finished rows are posted to the UI thread.
public partial class HistoryViewModel : ViewModelBase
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

    [ObservableProperty]
    public partial int LaneCount { get; private set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    public Task LatestLoad { get; private set; } = Task.CompletedTask;

    // A page that git's reader posted before the cancellation still arrives and is dropped.
    public override void Dispose()
    {
        _isDisposed = true;
        _repository.SnapshotChanged -= OnSnapshotChanged;
        _logRead.Cancel();
    }

    // A status change alone, such as a staged file, moves no commit and only adds or removes the working tree row.
    // The lists of branches are new objects after every read and are therefore compared by their items.
    private void OnSnapshotChanged()
    {
        var snapshot = _repository.Snapshot;
        if (snapshot.Head != _load.Head || !snapshot.Branches.SequenceEqual(_load.Branches))
        {
            Load();
        }
        else if (HasChanges(snapshot) != _load.HasWorkingTreeRow)
        {
            LayOutAgain();
        }
    }

    private static bool HasChanges(RepositorySnapshot snapshot) => snapshot.Status.Changes.Count > 0;

    private static Commit? WorkingTreeOf(RepositorySnapshot snapshot) =>
        HasChanges(snapshot) ? Commit.WorkingTree(snapshot.Head.CommitId) : null;

    [MemberNotNull(nameof(_load))]
    private void Load()
    {
        var snapshot = _repository.Snapshot;
        var load = new HistoryLoad(snapshot.Head, snapshot.Branches, WorkingTreeOf(snapshot));
        _load = load;
        LatestLoad = ReportFailuresAsync(() => ReadLogAsync(load));
    }

    // Git's reader calls the pager on the thread pool.
    // Each page is laid out there before it is posted.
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
    // The rows of the last load stay until the first page of the new one replaces them.
    private void Show(HistoryLoad load, IReadOnlyList<HistoryRowViewModel> rows)
    {
        if (_isDisposed || load != _load)
        {
            return;
        }

        load.Append(rows);
        ShowRows(load);
    }

    // A load without a commit shows its rows only at its end.
    private void End(HistoryLoad load)
    {
        load.HasEnded = true;
        if (!_isDisposed && load == _load)
        {
            ShowRows(load);
        }
    }

    // A load that has ended is laid out again from its commits on the thread pool without running git.
    // A load that still runs starts over because its commits are not all read yet.
    private void LayOutAgain()
    {
        if (!_load.HasEnded)
        {
            Load();
            return;
        }

        var snapshot = _repository.Snapshot;
        var commits = _load.Commits();
        var load = new HistoryLoad(_load.Head, _load.Branches, WorkingTreeOf(snapshot));
        _load = load;
        LatestLoad = LayOutAgainAsync(load, commits);
    }

    private async Task LayOutAgainAsync(HistoryLoad load, List<Commit> commits)
    {
        var rows = await Task.Run(() => load.LayOut(commits));
        Show(load, rows);
        End(load);
    }

    private void ShowRows(HistoryLoad load)
    {
        Rows = load.Rows;
        LaneCount = load.LaneCount;
        IsEmpty = load.Rows.Count == 0;
    }

    // The UI thread creates the graph and then the thread pool lays out its pages, one thread at a time.
    // The rows and the lane count belong to the UI thread.
    private class HistoryLoad
    {
        private readonly CommitGraph _graph;

        public HistoryLoad(RepositoryHead head, IReadOnlyList<Branch> branches, Commit? workingTree)
        {
            Head = head;
            Branches = branches;
            HasWorkingTreeRow = workingTree is not null;
            _graph = new CommitGraph(head.CommitId);
            Rows = [];
            if (workingTree is not null)
            {
                Append(LayOut([workingTree]));
            }
        }

        public RepositoryHead Head { get; }

        public IReadOnlyList<Branch> Branches { get; }

        public bool HasWorkingTreeRow { get; }

        public bool HasEnded { get; set; }

        public AvaloniaList<HistoryRowViewModel> Rows { get; }

        public int LaneCount { get; private set; }

        public List<HistoryRowViewModel> LayOut(IReadOnlyList<Commit> commits) =>
            [.. commits.Select(commit => new HistoryRowViewModel(commit, _graph.Add(commit)))];

        public void Append(IReadOnlyList<HistoryRowViewModel> rows)
        {
            LaneCount = rows.Select(row => row.GraphRow.LaneCount).Append(LaneCount).Max();
            Rows.AddRange(rows);
        }

        public List<Commit> Commits() => [.. Rows.Select(row => row.Commit).Where(commit => !commit.IsWorkingTree)];
    }
}
