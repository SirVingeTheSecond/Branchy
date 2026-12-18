namespace Branchy.Models;

public enum GraphEdgeKind
{
    // Runs from the top of the row to its bottom past the commit.
    Pass,
    Incoming,
    Outgoing
}

// Color is an index into the lane colors below GraphRow.ColorCount.
// IsDashed marks the line from the working tree to HEAD.
public readonly record struct GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color, bool IsDashed);

public enum GraphDotKind
{
    Commit,
    Head,
    WorkingTree
}

// A row stores no edge for a lane that passes the commit.
// Edges derives those from the incoming and outgoing edges and the lane colors.
public class GraphRow
{
    public const int ColorCount = 8;

    // Git Extensions draws at most 40 lanes as well.
    public const int MaxLanes = 40;

    private readonly GraphEdge[] _incoming;
    private readonly GraphEdge[] _outgoing;
    private readonly byte[] _topColors;
    private readonly int _dashedTopLane;
    private readonly int _passingLaneCount;

    // dashedTopLane is -1 when no lane at the top leads from the working tree to HEAD.
    // passingLaneCount counts the lanes at the bottom that come from the top, the commit's continuing lane included.
    public GraphRow(
        int commitLane,
        int dotColor,
        GraphDotKind dotKind,
        int laneCount,
        GraphEdge[] incoming,
        GraphEdge[] outgoing,
        byte[] topColors,
        byte[] bottomColors,
        int dashedTopLane,
        int passingLaneCount)
    {
        CommitLane = commitLane;
        DotColor = dotColor;
        DotKind = dotKind;
        LaneCount = laneCount;
        _incoming = incoming;
        _outgoing = outgoing;
        _topColors = topColors;
        BottomColors = bottomColors;
        _dashedTopLane = dashedTopLane;
        _passingLaneCount = passingLaneCount;
    }

    public int CommitLane { get; }

    public int DotColor { get; }

    public GraphDotKind DotKind { get; }

    // Includes the commit's lane and the lanes from MaxLanes on.
    public int LaneCount { get; }

    public byte[] BottomColors { get; }

    // A lane from MaxLanes on that passes into a stored lane starts at MaxLanes.
    // The first incoming edge is the commit's own lane because the commit's lane is the leftmost lane that waits for it.
    // That lane continues to the first parent with an outgoing edge unless the commit is a root.
    // Lanes that end at the dot leave no lane at the bottom.
    // Every lane after them therefore passes to the left.
    public IEnumerable<GraphEdge> Edges()
    {
        var shownBottomLanes = Math.Min(_passingLaneCount, MaxLanes);
        var nextIncoming = 0;
        var bottomLane = 0;
        for (var topLane = 0; topLane < MaxLanes && (bottomLane < shownBottomLanes || nextIncoming < _incoming.Length); topLane++)
        {
            if (nextIncoming < _incoming.Length && _incoming[nextIncoming].FromLane == topLane)
            {
                yield return _incoming[nextIncoming];
                if (nextIncoming == 0 && _outgoing.Length > 0)
                {
                    bottomLane++;
                }

                nextIncoming++;
                continue;
            }

            if (bottomLane < shownBottomLanes)
            {
                yield return new GraphEdge(GraphEdgeKind.Pass, topLane, bottomLane, _topColors[topLane], topLane == _dashedTopLane);
                bottomLane++;
            }
        }

        for (; bottomLane < shownBottomLanes; bottomLane++)
        {
            yield return new GraphEdge(GraphEdgeKind.Pass, MaxLanes, bottomLane, BottomColors[bottomLane], IsDashed: false);
        }

        for (; nextIncoming < _incoming.Length; nextIncoming++)
        {
            yield return _incoming[nextIncoming];
        }

        foreach (var edge in _outgoing)
        {
            yield return edge;
        }
    }
}
