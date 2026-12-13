using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Branchy.Models;

namespace Branchy.Views;

/// <summary>
/// Draws the graph of one row of the history.
/// Lane n is centered at <see cref="LaneWidth"/> times n plus half a lane.
/// The lines and the dot take their colors from the theme resources GraphLane0Brush to GraphLane7Brush.
/// A row with more than <see cref="GraphRow.MaxLanes"/> lanes shows a mark in one more column, where the lines from the lanes it does not draw start.
/// </summary>
/// <remarks>
/// The lane width, the curves and the dot follow SourceGit's commit graph.
/// </remarks>
public sealed class CommitGraphCell : Control
{
    public const double LaneWidth = 12;

    public static readonly StyledProperty<GraphRow?> RowProperty = AvaloniaProperty.Register<CommitGraphCell, GraphRow?>(nameof(Row));

    /// <summary>
    /// The width of the graph column for a number of lanes.
    /// </summary>
    public static FuncValueConverter<int, GridLength> ColumnWidthOfLanes { get; } = new(lanes => new GridLength(Math.Max(DrawnColumns(lanes), 1) * LaneWidth));

    private const double DotRadius = 3;
    private const double LineThickness = 1.5;
    private const double MarkDotRadius = 1;
    private const double MarkDotSpacing = 3.5;
    private const string MarkBrushKey = "SystemControlForegroundBaseMediumBrush";
    private const string LaneBrushKeyPrefix = "GraphLane";
    private const string LaneBrushKeySuffix = "Brush";

    // A ring is filled with the background of the pane so that the lines into it end at its edge.
    private const string RingFillKey = "SystemControlBackgroundAltHighBrush";

    static CommitGraphCell()
    {
        AffectsRender<CommitGraphCell>(RowProperty);
    }

    public GraphRow? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Row is not { } row)
        {
            return;
        }

        var middle = Bounds.Height / 2;
        foreach (var edge in row.Edges())
        {
            DrawEdge(context, edge, row.CommitLane, middle);
        }

        if (row.CommitLane < GraphRow.MaxLanes)
        {
            DrawDot(context, row, middle);
        }

        if (row.LaneCount > GraphRow.MaxLanes)
        {
            DrawMoreLanesMark(context, middle);
        }
    }

    // The mark takes one column and one more empty column keeps it apart from the message.
    private static int DrawnColumns(int lanes) => lanes > GraphRow.MaxLanes ? GraphRow.MaxLanes + 2 : lanes;

    // An edge to or from a lane that is not drawn ends in the column of the mark.
    private static double CenterOf(int lane) => (Math.Min(lane, GraphRow.MaxLanes) * LaneWidth) + (LaneWidth / 2);

    // A passing edge that changes lanes bends in the upper half of the row and runs straight down in the lower half.
    // An outgoing edge that changes lanes curves from the dot to the bottom of the other lane.
    private void DrawEdge(DrawingContext context, GraphEdge edge, int commitLane, double middle)
    {
        var pen = new Pen(LaneBrush(edge.Color), LineThickness, edge.IsDashed ? DashStyle.Dash : null);
        var from = CenterOf(edge.FromLane);
        var to = CenterOf(edge.ToLane);
        var bottom = Bounds.Height;
        switch (edge.Kind)
        {
            case GraphEdgeKind.Pass:
                context.DrawLine(pen, new Point(from, 0), new Point(to, middle));
                context.DrawLine(pen, new Point(to, middle), new Point(to, bottom));
                break;
            case GraphEdgeKind.Incoming:
                context.DrawLine(pen, new Point(from, 0), new Point(CenterOf(commitLane), middle));
                break;
            case GraphEdgeKind.Outgoing when edge.FromLane == edge.ToLane:
                context.DrawLine(pen, new Point(from, middle), new Point(to, bottom));
                break;
            case GraphEdgeKind.Outgoing:
                var curve = new StreamGeometry();
                using (var geometry = curve.Open())
                {
                    geometry.BeginFigure(new Point(from, middle), isFilled: false);
                    geometry.QuadraticBezierTo(new Point(to, middle), new Point(to, bottom));
                    geometry.EndFigure(isClosed: false);
                }

                context.DrawGeometry(null, pen, curve);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(edge), edge.Kind, "Unknown graph edge kind.");
        }
    }

    // A commit is a filled dot and HEAD and the working tree are rings.
    private void DrawDot(DrawingContext context, GraphRow row, double middle)
    {
        var brush = LaneBrush(row.DotColor);
        var center = new Point(CenterOf(row.CommitLane), middle);
        var isRing = row.DotKind != GraphDotKind.Commit;
        var fill = isRing ? Resource(RingFillKey) : brush;
        context.DrawEllipse(fill, isRing ? new Pen(brush, LineThickness) : null, center, DotRadius, DotRadius);
    }

    // Three small dots side by side in the column after the last drawn lane.
    private void DrawMoreLanesMark(DrawingContext context, double middle)
    {
        var brush = Resource(MarkBrushKey);
        var center = CenterOf(GraphRow.MaxLanes);
        for (var dot = -1; dot <= 1; dot++)
        {
            context.DrawEllipse(brush, null, new Point(center + (dot * MarkDotSpacing), middle), MarkDotRadius, MarkDotRadius);
        }
    }

    private IBrush? LaneBrush(int color) => Resource($"{LaneBrushKeyPrefix}{color}{LaneBrushKeySuffix}");

    private IBrush? Resource(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var resource) ? resource as IBrush : null;
}
