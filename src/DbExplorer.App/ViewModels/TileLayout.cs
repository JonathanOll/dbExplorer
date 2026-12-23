using Avalonia;

namespace DbExplorer.App.ViewModels;

/// <summary>Where a tile sits in its row.</summary>
public sealed record TileSlot(int Row, double X, double Width);

/// <summary>A move by drag and drop: the tile's new index, and the insertion line to draw.</summary>
public sealed record TileDrop(int Index, Rect Line);

/// <summary>The geometry of a 12-column flow of tiles, without a window.</summary>
public static class TileLayout
{
    private const int Columns = 12;
    private const double LineThickness = 3;

    /// <summary>
    /// Fills rows left to right in order. A tile narrower than <paramref name="minWidth"/> takes the next width up; rows of
    /// such a narrow layout then share the whole width, so that nothing is left alone beside a hole.
    /// </summary>
    public static IReadOnlyList<TileSlot> Flow(IReadOnlyList<int> spans, double width, double gap, double minWidth)
    {
        var unit = (width - (Columns - 1) * gap) / Columns;
        double WidthOf(int span) => unit * span + gap * (span - 1);

        var widened = false;
        var effective = spans.Select(s =>
        {
            var span = Math.Clamp(s, 1, Columns);
            while (span < Columns && WidthOf(span) < minWidth - 0.5)
            {
                span = span < 6 ? 6 : Columns;
                widened = true;
            }
            return span;
        }).ToList();

        var slots = new List<TileSlot>(effective.Count);
        for (int start = 0, row = 0; start < effective.Count; row++)
        {
            var end = start;
            var used = 0;
            while (end < effective.Count && used + effective[end] <= Columns) used += effective[end++];
            var column = 0;
            var x = 0d;
            var free = width - gap * (end - start - 1);
            for (var i = start; i < end; i++)
            {
                var w = Math.Max(0, widened ? free * effective[i] / used : WidthOf(effective[i]));
                slots.Add(new TileSlot(row, widened ? x : column * (unit + gap), w));
                column += effective[i];
                x += w + gap;
            }
            start = end;
        }
        return slots;
    }

    /// <summary>Where dropping tile <paramref name="dragged"/> at <paramref name="at"/> would put it; null when nothing moves.</summary>
    public static TileDrop? Drop(IReadOnlyList<Rect> tiles, int dragged, Point at, double panelWidth, double gap)
    {
        if (dragged < 0 || dragged >= tiles.Count) return null;
        // Tiles of a row share their top.
        var rows = Enumerable.Range(0, tiles.Count).GroupBy(i => Math.Round(tiles[i].Y)).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        var row = rows.FirstOrDefault(r => at.Y <= r.Max(i => tiles[i].Bottom) + gap / 2) ?? rows[^1];
        var top = tiles[row[0]].Y;
        var height = row.Max(i => tiles[i].Height);

        int insert;
        Rect line;
        if (row.Count == 1 && tiles[row[0]].Width >= panelWidth * 0.9)
        {
            // A tile alone on a full row: above or below it.
            var tile = tiles[row[0]];
            var after = at.Y > tile.Center.Y;
            insert = after ? row[0] + 1 : row[0];
            var y = after ? tile.Bottom + gap / 2 : tile.Y - gap / 2;
            line = new Rect(tile.X, y - LineThickness / 2, tile.Width, LineThickness);
        }
        else
        {
            var before = row.FindIndex(i => at.X < tiles[i].Center.X);
            insert = before < 0 ? row[^1] + 1 : row[before];
            var x = before < 0 ? tiles[row[^1]].Right + gap / 2 : tiles[row[before]].X - gap / 2;
            line = new Rect(x - LineThickness / 2, top, LineThickness, height);
        }

        var index = insert > dragged ? insert - 1 : insert;
        return index == dragged ? null : new TileDrop(index, line);
    }
}
