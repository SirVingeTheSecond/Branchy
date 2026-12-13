namespace Branchy.Models;

public enum GraphEdgeKind
{
    /// <summary>
    /// Runs from the top of the row to its bottom past the commit.
    /// </summary>
    Pass,

    /// <summary>
    /// Runs from the top of the row into the commit's dot.
    /// </summary>
    Incoming,

    /// <summary>
    /// Runs from the commit's dot to the bottom of the row.
    /// </summary>
    Outgoing
}

/// <summary>
/// One line of the graph within one row.
/// Lanes are counted from 0 at the left.
/// </summary>
/// <param name="Color">An index into the lane colors, from 0 to <see cref="GraphRow.ColorCount"/> minus 1.</param>
/// <param name="IsDashed">Whether the edge is on the line from the working tree to HEAD.</param>
public readonly record struct GraphEdge(GraphEdgeKind Kind, int FromLane, int ToLane, int Color, bool IsDashed);

public enum GraphDotKind
{
    Commit,
    Head,
    WorkingTree
}

/// <summary>
/// Everything the graph cell of one row of the history draws.
/// The row stores the lines into and out of the commit's dot and the colors of the open lanes at its top and bottom.
/// The lines that pass the commit follow from these.
/// The row therefore stores no edge for a lane that passes it.
/// Lanes from <see cref="MaxLanes"/> on are not stored, as Git Extensions draws at most 40 lanes.
/// </summary>
public sealed class GraphRow
{
    /// <summary>
    /// How many lane colors the graph cycles through.
    /// </summary>
    public const int ColorCount = 8;

    /// <summary>
    /// The most lanes a row stores and draws.
    /// </summary>
    public const int MaxLanes = 40;

    private readonly GraphEdge[] _incoming;
    private readonly GraphEdge[] _outgoing;
    private readonly byte[] _topColors;
    private readonly int _dashedTopLane;
    private readonly int _passingLaneCount;

    /// <param name="incoming">The incoming edges in the order of their lanes at the top.</param>
    /// <param name="outgoing">The outgoing edges, the first parent first.</param>
    /// <param name="topColors">The colors of the lanes at the top, the bottom colors of the row before.</param>
    /// <param name="bottomColors">The colors of the lanes at the bottom.</param>
    /// <param name="dashedTopLane">The lane at the top on the line from the working tree to HEAD, or -1.</param>
    /// <param name="passingLaneCount">How many lanes at the bottom come from the top, the commit's continuing lane included.</param>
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

    /// <summary>
    /// How many lanes the row uses, the commit's lane and the lanes from <see cref="MaxLanes"/> on included.
    /// </summary>
    public int LaneCount { get; }

    /// <summary>
    /// The colors of the lanes at the bottom of the row, at most <see cref="MaxLanes"/>.
    /// The next row shares the array when its lanes keep their colors.
    /// </summary>
    public byte[] BottomColors { get; }

    /// <summary>
    /// The edges of the row in the order of their lanes at the top, then the outgoing edges.
    /// A lane from <see cref="MaxLanes"/> on that passes into a stored lane starts at <see cref="MaxLanes"/>.
    /// </summary>
    // The first incoming edge is the commit's own lane because the commit's lane is the leftmost lane that waits for it.
    // That lane continues to the first parent unless the commit is a root.
    // A continuing lane always has the outgoing edge to the first parent.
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
