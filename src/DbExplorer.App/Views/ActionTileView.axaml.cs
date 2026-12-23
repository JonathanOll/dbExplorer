using Avalonia;
using Avalonia.Controls;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>One tile of an action tab. All state and behaviour are in the view models.</summary>
public partial class ActionTileView : UserControl
{
    private const double CompactResults = 250;
    private const double CompactGrid = 210;
    private const double CompactSql = 130;
    private const double MinSql = 44;
    private const double MinGrid = 90;

    public static readonly StyledProperty<double> ResultsMaxHeightProperty =
        AvaloniaProperty.Register<ActionTileView, double>(nameof(ResultsMaxHeight), CompactResults);

    public static readonly StyledProperty<double> GridMaxHeightProperty =
        AvaloniaProperty.Register<ActionTileView, double>(nameof(GridMaxHeight), CompactGrid);

    public static readonly StyledProperty<double> SqlMaxHeightProperty =
        AvaloniaProperty.Register<ActionTileView, double>(nameof(SqlMaxHeight), CompactSql);

    public ActionTileView()
    {
        InitializeComponent();
        // With a height of its own, a grid fills what the result area got, and scrolls inside.
        ResultsScroll.SizeChanged += (_, _) =>
        {
            if (_height is not null) GridMaxHeight = Math.Max(MinGrid, ResultsScroll.Bounds.Height);
        };
    }

    public double ResultsMaxHeight
    {
        get => GetValue(ResultsMaxHeightProperty);
        private set => SetValue(ResultsMaxHeightProperty, value);
    }

    public double GridMaxHeight
    {
        get => GetValue(GridMaxHeightProperty);
        private set => SetValue(GridMaxHeightProperty, value);
    }

    public double SqlMaxHeight
    {
        get => GetValue(SqlMaxHeightProperty);
        private set => SetValue(SqlMaxHeightProperty, value);
    }

    private int? _height;   // the one the user gave the tile
    private bool _showsSql, _showsResults;

    /// <summary>The height under which a button or a line would be cut; known once the tile was measured.</summary>
    public double NeededHeight { get; private set; }

    /// <summary>
    /// Room for results and SQL: compact, what the tab shows (enlarged), or what is left of the height the user gave, where
    /// both scroll.
    /// </summary>
    public void Fit(double? viewport, int? height, bool showsSql, bool showsResults)
    {
        _height = viewport is null ? height : null;
        _showsSql = showsSql;
        _showsResults = showsResults;
        MinHeight = viewport is { } room ? Math.Max(0, room) : 0;

        // The buttons stay at the bottom when a row stretches the tile; enlarged, the result follows them.
        var star = new GridLength(1, GridUnitType.Star);
        // A given height goes to the result; the SQL takes it only when there is none.
        var sql = _height is null ? viewport is null : !showsResults;
        Body.RowDefinitions[1].Height = sql ? star : GridLength.Auto;
        Body.RowDefinitions[3].Height = _height is not null && showsResults ? star : GridLength.Auto;

        if (viewport is { } all)
        {
            ResultsMaxHeight = Math.Max(CompactResults, all - 190);
            GridMaxHeight = Math.Max(CompactGrid, all - 200);
            SqlMaxHeight = Math.Max(CompactSql, all / 3);
        }
        else if (_height is not null)
        {
            ResultsMaxHeight = double.PositiveInfinity;
            SqlMaxHeight = showsResults ? Math.Max(MinSql, _height.Value / 3.0) : double.PositiveInfinity;
            GridMaxHeight = Math.Max(MinGrid, ResultsScroll.Bounds.Height);
        }
        else
        {
            ResultsMaxHeight = CompactResults;
            GridMaxHeight = CompactGrid;
            SqlMaxHeight = CompactSql;
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Border, padding, then the least a scrolling box is worth.
        var inner = new Size(Math.Max(0, availableSize.Width - 22), double.PositiveInfinity);
        TopPart.Measure(inner);
        ActionsPart.Measure(inner);
        NeededHeight = Math.Max(TileWidths.MinHeight, TopPart.DesiredSize.Height + ActionsPart.DesiredSize.Height + 16
            + (_showsSql ? MinSql : 0) + (_showsResults ? MinGrid : 0));
        if (_height is not { } wanted) return base.MeasureOverride(availableSize);
        var height = Math.Max(wanted, NeededHeight);
        base.MeasureOverride(availableSize.WithHeight(height));
        return new Size(availableSize.Width, height);
    }
}
