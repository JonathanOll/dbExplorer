using Avalonia;
using Avalonia.Controls;

namespace DbExplorer.App.Views;

/// <summary>One tile of an action tab. All state and behaviour are in the view models.</summary>
public partial class ActionTileView : UserControl
{
    private const double CompactResults = 250;
    private const double CompactGrid = 210;
    private const double CompactSql = 130;

    public static readonly StyledProperty<double> ResultsMaxHeightProperty =
        AvaloniaProperty.Register<ActionTileView, double>(nameof(ResultsMaxHeight), CompactResults);

    public static readonly StyledProperty<double> GridMaxHeightProperty =
        AvaloniaProperty.Register<ActionTileView, double>(nameof(GridMaxHeight), CompactGrid);

    public static readonly StyledProperty<double> SqlMaxHeightProperty =
        AvaloniaProperty.Register<ActionTileView, double>(nameof(SqlMaxHeight), CompactSql);

    public ActionTileView() => InitializeComponent();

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

    /// <summary>Room for results and SQL: compact, or (enlarged) what the tab shows.</summary>
    public void Fit(double? viewport)
    {
        if (viewport is { } height)
        {
            MinHeight = Math.Max(0, height);
            Body.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;   // the result follows the buttons
            ResultsMaxHeight = Math.Max(CompactResults, height - 190);
            GridMaxHeight = Math.Max(CompactGrid, height - 200);
            SqlMaxHeight = Math.Max(CompactSql, height / 3);
        }
        else
        {
            MinHeight = 0;
            Body.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
            ResultsMaxHeight = CompactResults;
            GridMaxHeight = CompactGrid;
            SqlMaxHeight = CompactSql;
        }
    }
}
