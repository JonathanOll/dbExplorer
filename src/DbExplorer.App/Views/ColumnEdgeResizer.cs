using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace DbExplorer.App.Views;

/// <summary>
/// A wider grab zone for resizing the columns of a <see cref="DataGrid"/>. The control only reacts to the last 5 px of a
/// header (a constant inside Avalonia), which forces the user to aim at the pixel: this takes the pointer over a few pixels
/// on both sides of the border. A double click on the border fits the column to its content.
/// </summary>
internal sealed class ColumnEdgeResizer
{
    /// <summary>Grab zone inside the header, left of its right border.</summary>
    internal const double InnerZone = 8;

    /// <summary>Grab zone inside the next header, right of the border (it resizes the column on the left).</summary>
    internal const double OuterZone = 4;

    private readonly DataGrid _grid;
    private DataGridColumn? _dragged;
    private double _startX;
    private double _startWidth;
    private InputElement? _cursorTarget;
    private IDisposable? _cursorOverride;

    private static Cursor? _resizeCursor;

    private ColumnEdgeResizer(DataGrid grid) => _grid = grid;

    public static void Attach(DataGrid grid)
    {
        var resizer = new ColumnEdgeResizer(grid);
        grid.AddHandler(InputElement.PointerPressedEvent, resizer.OnPressed, RoutingStrategies.Tunnel);
        grid.AddHandler(InputElement.PointerMovedEvent, resizer.OnMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        grid.AddHandler(InputElement.PointerReleasedEvent, resizer.OnReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        grid.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => resizer.End(), RoutingStrategies.Direct);
        grid.PointerExited += (_, _) => { if (resizer._dragged is null) resizer.HideCursor(); };
    }

    /// <summary>
    /// Which border of a header of width <paramref name="width"/> the horizontal position <paramref name="x"/> grabs:
    /// 1 its right border (resizes this column), -1 its left border (resizes the previous one), 0 none.
    /// </summary>
    internal static int EdgeAt(double x, double width)
    {
        if (x >= width - InnerZone && x <= width) return 1;
        if (x >= 0 && x <= OuterZone) return -1;
        return 0;
    }

    /// <summary>The width a drag of <paramref name="delta"/> px gives a column, kept inside its own limits.</summary>
    internal static double DraggedWidth(double startWidth, double delta, double min, double max) =>
        Math.Clamp(startWidth + delta, Math.Max(min, 1), double.IsFinite(max) ? max : double.MaxValue);

    private (DataGridColumn Column, DataGridColumnHeader Header)? ColumnAt(PointerEventArgs e)
    {
        if (e.Source is not Visual source) return null;
        var header = source.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true);
        if (header is null || header.Bounds.Width <= 0) return null;
        var edge = EdgeAt(e.GetPosition(header).X, header.Bounds.Width);
        if (edge == 0) return null;
        var column = ColumnOf(header);
        if (edge < 0)
        {
            var previous = column is null ? null : _grid.Columns.Where(c => c.IsVisible && c.DisplayIndex < column.DisplayIndex)
                .OrderByDescending(c => c.DisplayIndex).FirstOrDefault();
            column = previous;
        }
        return column is { CanUserResize: true } && _grid.CanUserResizeColumns ? (column, header) : null;
    }

    // The header content is what the column was given as Header: that is the only public link from a header to its column.
    private DataGridColumn? ColumnOf(DataGridColumnHeader header) =>
        header.Content is null ? null : _grid.Columns.FirstOrDefault(c => ReferenceEquals(c.Header, header.Content));

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_grid).Properties.IsLeftButtonPressed || ColumnAt(e) is not { } hit) return;
        var column = hit.Column;
        e.Handled = true;   // the grid's own 5 px resize must not start a second drag
        if (e.ClickCount >= 2)
        {
            column.Width = DataGridLength.Auto;
            return;
        }
        _dragged = column;
        _startX = e.GetPosition(_grid).X;
        _startWidth = column.ActualWidth;
        e.Pointer.Capture(_grid);
        ShowCursor(_grid);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_dragged is { } column)
        {
            column.Width = new DataGridLength(DraggedWidth(_startWidth, e.GetPosition(_grid).X - _startX, column.MinWidth, column.MaxWidth));
            e.Handled = true;
            return;
        }
        if (e.Source is InputElement under && e.Pointer.Type == PointerType.Mouse && ColumnAt(e) is not null) ShowCursor(under);
        else HideCursor();
    }

    // The name band (hand) and the filter box (I-beam) have their own cursor, which hides one set on the grid: the resize
    // cursor goes on the element under the pointer itself, above its local value, and is taken back when the pointer leaves.
    private void ShowCursor(InputElement target)
    {
        if (ReferenceEquals(target, _cursorTarget)) return;
        HideCursor();
        _cursorTarget = target;
        _cursorOverride = target.SetValue(InputElement.CursorProperty,
            _resizeCursor ??= new Cursor(StandardCursorType.SizeWestEast), BindingPriority.Animation);
    }

    private void HideCursor()
    {
        _cursorOverride?.Dispose();
        _cursorOverride = null;
        _cursorTarget = null;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragged is null) return;
        e.Pointer.Capture(null);
        End();
    }

    private void End()
    {
        _dragged = null;
        HideCursor();
    }
}
