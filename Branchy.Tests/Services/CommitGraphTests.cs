using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class CommitGraphTests
{
    // A history lists commits top down as "id:parent,parent".
    // The working tree has the empty id.
    // A row reads "lane/lane count" with h for the HEAD dot and w for the working tree dot.
    // Its edges follow as "kind from>to" with ~ for a dashed edge.
    // P is a passing edge, I an incoming one and O an outgoing one.
    [Theory]
    [InlineData("c:b b:a a:", "0/1 O0>0 | 0/1 I0>0 O0>0 | 0/1 I0>0")]
    [InlineData("d:b c:b b:a a:", "0/1 O0>0 | 1/2 P0>0 O1>1 | 0/2 I0>0 I1>0 O0>0 | 0/1 I0>0")]
    [InlineData("n:m m:c,b c:a b:a a:", "0/1 O0>0 | 0/2 I0>0 O0>0 O0>1 | 0/2 I0>0 P1>1 O0>0 | 1/2 P0>0 I1>1 O1>1 | 0/2 I0>0 I1>0")]
    [InlineData("m:x,y,z x: y: z:", "0/3 O0>0 O0>1 O0>2 | 0/3 I0>0 P1>0 P2>1 | 0/2 I0>0 P1>0 | 0/1 I0>0")]
    [InlineData("d:a c:a b:a a:", "0/1 O0>0 | 1/2 P0>0 O1>1 | 2/3 P0>0 P1>1 O2>2 | 0/3 I0>0 I1>0 I2>0")]
    [InlineData("m:c,r r: c:a a:", "0/2 O0>0 O0>1 | 1/2 P0>0 I1>1 | 0/1 I0>0 O0>0 | 0/1 I0>0")]
    [InlineData("b:a x: a:", "0/1 O0>0 | 1/2 P0>0 | 0/1 I0>0")]
    [InlineData(":h m:x,h x:a h:a a:", "0/1w O0>0~ | 1/2 P0>0~ O1>1 O1>0 | 1/2 P0>0~ I1>1 O1>1 | 0/2h I0>0~ P1>1 O0>0 | 0/2 I0>0 I1>0", "h")]
    [InlineData(":b c:b b:a a:", "0/1w O0>0~ | 1/2 P0>0~ O1>1 | 0/2h I0>0~ I1>0 O0>0 | 0/1 I0>0", "b")]
    public void Add_WithCommits_DrawsTheExpectedRows(string history, string expectedRows, string? headCommitId = null)
    {
        var graph = new CommitGraph(headCommitId);

        var rows = CommitsOf(history).Select(graph.Add);

        string.Join(" | ", rows.Select(Describe)).Should().Be(expectedRows);
    }

    // Eight tips use all eight colors.
    // The root ends the lane of color 3, and the next tip must reuse that color before the queue starts over at 0.
    [Fact]
    public void Add_AfterALaneEnds_GivesTheNextNewLaneItsColor()
    {
        var graph = new CommitGraph(headCommitId: null);
        var tips = string.Join(' ', Enumerable.Range(0, GraphRow.ColorCount).Select(tip => $"t{tip}:p{tip}"));

        var rows = CommitsOf($"{tips} p3: t8:p8").Select(graph.Add).ToList();

        rows[^2].DotColor.Should().Be(3);
        rows[^1].DotColor.Should().Be(rows[^2].DotColor);
    }

    // Each tip opens its own lane, and the root of the first tip ends lane 0.
    // Every other lane then moves one lane to the left, and the first lane beyond the stored ones moves into the last stored lane.
    [Fact]
    public void Add_WithMoreLanesThanStored_StartsTheLaneFromBeyondAtTheMark()
    {
        var graph = new CommitGraph(headCommitId: null);
        var tips = string.Join(' ', Enumerable.Range(0, GraphRow.MaxLanes + 2).Select(tip => $"t{tip}:p{tip}"));

        var row = CommitsOf($"{tips} p0:").Select(graph.Add).ToList()[^1];

        row.LaneCount.Should().Be(GraphRow.MaxLanes + 2);
        row.Edges().Should().Contain(new GraphEdge(GraphEdgeKind.Pass, GraphRow.MaxLanes, GraphRow.MaxLanes - 1, row.BottomColors[^1], IsDashed: false));
        row.Edges().Should().OnlyContain(edge => edge.ToLane < GraphRow.MaxLanes);
    }

    private static IEnumerable<Commit> CommitsOf(string history) =>
        history.Split(' ').Select(entry => entry.Split(':')).Select(parts => new Commit(
            parts[0],
            parts[0],
            parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries),
            "Author",
            DateTimeOffset.UnixEpoch,
            "Subject",
            []));

    private static string Describe(GraphRow row) =>
        string.Join(' ', row.Edges().Select(Describe).Prepend($"{row.CommitLane}/{row.LaneCount}{DotLetters[row.DotKind]}"));

    private static string Describe(GraphEdge edge) =>
        $"{edge.Kind.ToString()[0]}{edge.FromLane}>{edge.ToLane}{(edge.IsDashed ? "~" : string.Empty)}";

    private static readonly Dictionary<GraphDotKind, string> DotLetters = new()
    {
        [GraphDotKind.Commit] = string.Empty,
        [GraphDotKind.Head] = "h",
        [GraphDotKind.WorkingTree] = "w"
    };
}
