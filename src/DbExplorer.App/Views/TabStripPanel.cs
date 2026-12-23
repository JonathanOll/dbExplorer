using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;

namespace DbExplorer.App.Views;

/// <summary>
/// Items panel of the document tab strip: tabs sit side by side at their natural width; when they no longer fit they
/// shrink evenly (like browser tabs) instead of wrapping onto a second row, down to <see cref="MinTabWidth"/>.
/// The selected tab never shrinks: it is how the user reads which view is on screen.
/// </summary>
public sealed class TabStripPanel : Panel
{
    public const double MinTabWidth = 96;
    /// <summary>Floor of the other tabs when the selected one needs the room to stay whole.</summary>
    public const double CrowdedTabWidth = 56;
    private double[] _natural = [];

    static TabStripPanel() =>
        SelectingItemsControl.IsSelectedProperty.Changed.AddClassHandler<TabItem>((tab, _) =>
            (tab.GetVisualParent() as TabStripPanel)?.InvalidateMeasure());

    protected override Size MeasureOverride(Size availableSize)
    {
        var natural = _natural = new double[Children.Count];
        double total = 0, height = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(double.PositiveInfinity, availableSize.Height));
            natural[i] = Children[i].DesiredSize.Width;
            total += natural[i];
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }

        if (total <= availableSize.Width || double.IsInfinity(availableSize.Width)) return new Size(total, height);

        var widths = Shrink(natural, availableSize.Width, Selected());
        for (var i = 0; i < Children.Count; i++) Children[i].Measure(new Size(widths[i], availableSize.Height));
        return new Size(Math.Min(widths.Sum(), availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // the natural widths of the last measure: DesiredSize already holds the shrunk ones
        var widths = _natural.Sum() <= finalSize.Width ? _natural : Shrink(_natural, finalSize.Width, Selected());
        double x = 0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
        }
        return finalSize;
    }

    private int Selected()
    {
        for (var i = 0; i < Children.Count; i++)
            if (Children[i] is TabItem { IsSelected: true }) return i;
        return -1;
    }

    /// <summary>Water-filling: short tabs keep their width, the long ones share what is left.</summary>
    private static double[] Shrink(double[] natural, double available, int selected)
    {
        var widths = (double[])natural.Clone();
        var open = Enumerable.Range(0, natural.Length).ToList();
        var left = available;
        var floor = MinTabWidth;
        if (selected >= 0)
        {
            open.Remove(selected);
            left -= natural[selected];
            if (open.Count > 0) floor = Math.Clamp(left / open.Count, CrowdedTabWidth, MinTabWidth);
        }
        while (open.Count > 0)
        {
            var share = Math.Max(floor, left / open.Count);
            var fitting = open.Where(i => natural[i] <= share).ToList();
            if (fitting.Count == 0)
            {
                foreach (var i in open) widths[i] = share;
                break;
            }
            foreach (var i in fitting)
            {
                widths[i] = natural[i];
                left -= natural[i];
                open.Remove(i);
            }
        }
        return widths;
    }
}
