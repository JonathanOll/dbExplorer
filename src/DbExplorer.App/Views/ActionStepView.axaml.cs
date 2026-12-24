using Avalonia;
using Avalonia.Controls;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>One step of an action tab. All state and behaviour are in the view models.</summary>
public partial class ActionStepView : UserControl
{
    private const double CompactResults = 300;
    private const double CompactGrid = 262;
    private const double CompactSql = 190;
    private const double MinSql = 44;
    private const double MinGrid = 90;

    // Around the text of the card: timeline, padding, border and the indent under the step number.
    private const double Chrome = 48 + 32 + 2 + 22;

    public static readonly StyledProperty<double> ResultsMaxHeightProperty =
        AvaloniaProperty.Register<ActionStepView, double>(nameof(ResultsMaxHeight), CompactResults);

    public static readonly StyledProperty<double> GridMaxHeightProperty =
        AvaloniaProperty.Register<ActionStepView, double>(nameof(GridMaxHeight), CompactGrid);

    public static readonly StyledProperty<double> SqlMaxHeightProperty =
        AvaloniaProperty.Register<ActionStepView, double>(nameof(SqlMaxHeight), CompactSql);

    public ActionStepView()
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

    private int? _height;   // the one the user gave the step
    private bool _showsSql, _showsResults;

    /// <summary>The card's height under which a button or a line would be cut; known once the step was measured.</summary>
    public double NeededHeight { get; private set; }

    /// <summary>The card's height as laid out.</summary>
    public double CardHeight => Card.Bounds.Height;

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
        Classes.Set("alone", viewport is not null);

        var star = new GridLength(1, GridUnitType.Star);
        // A given height goes to the result; the SQL takes it only when there is none. Enlarged, the result follows.
        var sql = _height is not null && !showsResults;
        Body.RowDefinitions[1].Height = sql ? star : GridLength.Auto;
        Body.RowDefinitions[3].Height = _height is not null && showsResults ? star : GridLength.Auto;

        if (viewport is { } all)
        {
            ResultsMaxHeight = Math.Max(CompactResults, all - 170);
            GridMaxHeight = Math.Max(CompactGrid, all - 180);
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
            Card.Height = double.NaN;
        }
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Padding and border of the card, then the least a scrolling box is worth.
        var inner = new Size(Math.Max(0, availableSize.Width - Chrome), double.PositiveInfinity);
        TopPart.Measure(inner.WithWidth(inner.Width + 22));
        StatusPart.Measure(inner);
        NeededHeight = Math.Max(ActionCard.MinHeight, TopPart.DesiredSize.Height + StatusPart.DesiredSize.Height + 28
            + (_showsSql ? MinSql + 10 : 0) + (_showsResults ? MinGrid + 8 : 0));
        Card.Height = _height is { } wanted ? Math.Max(wanted, NeededHeight) : double.NaN;
        return base.MeasureOverride(availableSize);
    }
}
