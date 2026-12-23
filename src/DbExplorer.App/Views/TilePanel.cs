using Avalonia;
using Avalonia.Controls;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>
/// Tiles in a 12-column flow (<see cref="TileLayout"/>). The tiles of a row that are not expanded take the same height, so
/// their buttons line up; an expanded one (SQL or result open) keeps its own and does not stretch its neighbours.
/// </summary>
public sealed class TilePanel : Panel
{
    public const double Gap = 10;
    private const double MinTileWidth = 270;

    public static readonly AttachedProperty<int> SpanProperty = AvaloniaProperty.RegisterAttached<TilePanel, Control, int>("Span", 12);
    public static readonly AttachedProperty<bool> IsExpandedProperty = AvaloniaProperty.RegisterAttached<TilePanel, Control, bool>("IsExpanded");

    static TilePanel() => AffectsParentMeasure<TilePanel>(SpanProperty, IsExpandedProperty);

    public static void SetSpan(Control tile, int span) => tile.SetValue(SpanProperty, span);

    public static int GetSpan(Control tile) => tile.GetValue(SpanProperty);

    public static void SetIsExpanded(Control tile, bool expanded) => tile.SetValue(IsExpandedProperty, expanded);

    public static bool GetIsExpanded(Control tile) => tile.GetValue(IsExpandedProperty);

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsFinite(available.Width) ? available.Width : 900;
        var tiles = Children.Where(c => c.IsVisible).ToList();
        var slots = TileLayout.Flow(tiles.Select(GetSpan).ToList(), width, Gap, MinTileWidth);
        for (var i = 0; i < tiles.Count; i++) tiles[i].Measure(new Size(slots[i].Width, double.PositiveInfinity));
        var rows = tiles.Select((t, i) => (Tile: t, slots[i].Row)).GroupBy(t => t.Row)
            .Select(r => r.Max(t => t.Tile.DesiredSize.Height)).ToList();
        return new Size(width, rows.Sum() + Gap * Math.Max(0, rows.Count - 1));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var tiles = Children.Where(c => c.IsVisible).ToList();
        var slots = TileLayout.Flow(tiles.Select(GetSpan).ToList(), final.Width, Gap, MinTileWidth);
        var y = 0d;
        foreach (var row in tiles.Select((t, i) => (Tile: t, Slot: slots[i])).GroupBy(t => t.Slot.Row))
        {
            var compact = row.Where(t => !GetIsExpanded(t.Tile)).Select(t => t.Tile.DesiredSize.Height).DefaultIfEmpty(0).Max();
            foreach (var (tile, slot) in row)
                tile.Arrange(new Rect(slot.X, y, slot.Width, GetIsExpanded(tile) ? tile.DesiredSize.Height : compact));
            y += row.Max(t => t.Tile.DesiredSize.Height) + Gap;
        }
        return final;
    }
}
