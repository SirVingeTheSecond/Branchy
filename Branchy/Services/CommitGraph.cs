using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Lays out the graph of the history one commit at a time.
/// It keeps the open lanes between commits.
/// The next page of a log therefore continues where the last one ended.
/// Every commit must come after all its children, as <c>git log --topo-order</c> lists them.
/// The working tree is laid out like a commit.
/// Its lane is dashed until it reaches HEAD and continues solid from there.
/// </summary>
/// <remarks>
/// The algorithm is SourceGit's <c>CommitGraph.Generate</c> (src/Models/CommitGraph.cs, MIT license).
/// SourceGit draws polylines over many rows in one control.
/// Branchy returns one <see cref="GraphRow"/> per commit instead.
/// Each row of the virtualized list then draws its own graph cell.
/// </remarks>
public sealed class CommitGraph(string? headCommitId)
{
    private readonly List<Lane> _lanes = [];

    // One lane for each commit that lanes wait for.
    // The other lanes that wait for the same commit are linked from it.
    private readonly Dictionary<string, Lane> _laneWaitingFor = [];

    private readonly List<Lane> _waiting = [];
    private readonly Queue<int> _freeColors = new();
    private readonly List<GraphEdge> _incoming = [];
    private readonly List<GraphEdge> _outgoing = [];
    private byte[] _bottomColors = [];
    private Lane? _dashedLane;

    // A history can have a hundred lanes open at every commit.
    // The lanes that wait for a commit are therefore looked up by its id instead of by a walk over every lane.
    public GraphRow Add(Commit commit)
    {
        _incoming.Clear();
        var laneCountBefore = _lanes.Count;
        var dashedTopLane = _dashedLane?.Index ?? -1;
        var waiting = TakeLanesWaitingFor(commit.Id);

        // The first lane that waits for the commit becomes its lane.
        // Every other lane that waits for it is a branch that forked from it and ends here.
        var commitLane = waiting.Count > 0 ? waiting[0] : null;
        var commitLaneIndex = commitLane?.Index ?? laneCountBefore;
        foreach (var lane in waiting)
        {
            AddIfStored(_incoming, new GraphEdge(GraphEdgeKind.Incoming, lane.Index, commitLaneIndex, lane.Color, lane == _dashedLane));
        }

        RemoveEndingLanes(commit, waiting);
        // The dashed lane waits for HEAD and therefore continues solid or ends here.
        if (commit.Id == headCommitId)
        {
            _dashedLane = null;
        }

        var passingLaneCount = _lanes.Count;
        var dotColor = commitLane?.Color ?? AddTip(commit);
        AddOutgoingEdges(commit, commitLaneIndex);

        var topColors = _bottomColors;
        _bottomColors = BottomColors(topColors);
        var laneCount = Math.Max(Math.Max(laneCountBefore, _lanes.Count), commitLaneIndex + 1);
        return new GraphRow(
            commitLaneIndex, dotColor, DotKindOf(commit), laneCount, [.. _incoming], [.. _outgoing], topColors, _bottomColors, dashedTopLane, passingLaneCount);
    }

    // Returns the lanes that wait for the commit from left to right.
    private List<Lane> TakeLanesWaitingFor(string commitId)
    {
        _waiting.Clear();
        if (_laneWaitingFor.Remove(commitId, out var lane))
        {
            for (Lane? next = lane; next is not null; next = next.NextWaitingForTheSameCommit)
            {
                _waiting.Add(next);
            }

            _waiting.Sort((first, second) => first.Index.CompareTo(second.Index));
        }

        return _waiting;
    }

    // The commit's lane continues to its first parent unless the commit is a root.
    // Every other waiting lane ends and gives its color back.
    private void RemoveEndingLanes(Commit commit, List<Lane> waiting)
    {
        var continuingLaneCount = commit.ParentIds.Count > 0 && waiting.Count > 0 ? 1 : 0;
        if (continuingLaneCount == 1)
        {
            Wait(waiting[0], commit.ParentIds[0]);
        }

        if (waiting.Count == continuingLaneCount)
        {
            return;
        }

        var ended = waiting[continuingLaneCount..];
        foreach (var lane in ended)
        {
            Free(lane.Color);
        }

        _lanes.RemoveAll(ended.Contains);
        for (var index = ended[0].Index; index < _lanes.Count; index++)
        {
            _lanes[index].Index = index;
        }
    }

    // A lane that waits for the same commit as another lane is linked to it.
    private void Wait(Lane lane, string commitId)
    {
        lane.NextWaitingForTheSameCommit = _laneWaitingFor.GetValueOrDefault(commitId);
        _laneWaitingFor[commitId] = lane;
    }

    private Lane AddLane(string commitId)
    {
        var lane = new Lane(NextColor()) { Index = _lanes.Count };
        _lanes.Add(lane);
        Wait(lane, commitId);
        return lane;
    }

    // An edge between two lanes from GraphRow.MaxLanes on is never drawn.
    private static void AddIfStored(List<GraphEdge> edges, GraphEdge edge)
    {
        if (edge.FromLane < GraphRow.MaxLanes || edge.ToLane < GraphRow.MaxLanes)
        {
            edges.Add(edge);
        }
    }

    // Consecutive rows share one array while the stored lanes keep their colors.
    private byte[] BottomColors(byte[] topColors)
    {
        var storedLaneCount = Math.Min(_lanes.Count, GraphRow.MaxLanes);
        if (topColors.Length == storedLaneCount && MatchesLaneColors(topColors))
        {
            return topColors;
        }

        var colors = new byte[storedLaneCount];
        for (var index = 0; index < storedLaneCount; index++)
        {
            colors[index] = (byte)_lanes[index].Color;
        }

        return colors;
    }

    private bool MatchesLaneColors(byte[] colors)
    {
        for (var index = 0; index < colors.Length; index++)
        {
            if (colors[index] != _lanes[index].Color)
            {
                return false;
            }
        }

        return true;
    }

    private GraphDotKind DotKindOf(Commit commit) => commit switch
    {
        { IsWorkingTree: true } => GraphDotKind.WorkingTree,
        _ when commit.Id == headCommitId => GraphDotKind.Head,
        _ => GraphDotKind.Commit
    };

    // A commit no lane waits for is a branch tip and starts a lane at the right end.
    // A tip that is also a root starts no lane and gets the first color.
    private int AddTip(Commit commit)
    {
        if (commit.ParentIds.Count == 0)
        {
            return 0;
        }

        var lane = AddLane(commit.ParentIds[0]);
        if (commit.IsWorkingTree)
        {
            _dashedLane = lane;
        }

        return lane.Color;
    }

    // The first parent continues the commit's lane.
    // Every other parent joins the lane that already waits for it or starts one at the right end.
    // Only the working tree row draws its line dashed, also when a merge joins the dashed lane to HEAD.
    private void AddOutgoingEdges(Commit commit, int commitLaneIndex)
    {
        _outgoing.Clear();
        for (var parent = 0; parent < commit.ParentIds.Count; parent++)
        {
            var parentId = commit.ParentIds[parent];
            var lane = parent == 0 ? _lanes[commitLaneIndex] : LeftmostLaneWaitingFor(parentId) ?? AddLane(parentId);
            AddIfStored(_outgoing, new GraphEdge(GraphEdgeKind.Outgoing, commitLaneIndex, lane.Index, lane.Color, commit.IsWorkingTree));
        }
    }

    private Lane? LeftmostLaneWaitingFor(string commitId)
    {
        var leftmost = _laneWaitingFor.GetValueOrDefault(commitId);
        for (var next = leftmost?.NextWaitingForTheSameCommit; next is not null; next = next.NextWaitingForTheSameCommit)
        {
            if (next.Index < leftmost!.Index)
            {
                leftmost = next;
            }
        }

        return leftmost;
    }

    private int NextColor()
    {
        if (_freeColors.Count == 0)
        {
            for (var color = 0; color < GraphRow.ColorCount; color++)
            {
                _freeColors.Enqueue(color);
            }
        }

        return _freeColors.Dequeue();
    }

    private void Free(int color)
    {
        if (!_freeColors.Contains(color))
        {
            _freeColors.Enqueue(color);
        }
    }

    private sealed class Lane(int color)
    {
        public int Color { get; } = color;

        /// <summary>
        /// The position of the lane from 0 at the left.
        /// </summary>
        public int Index { get; set; }

        public Lane? NextWaitingForTheSameCommit { get; set; }
    }
}
