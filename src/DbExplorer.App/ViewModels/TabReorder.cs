namespace DbExplorer.App.ViewModels;

/// <summary>Where a dragged document tab lands, from the pointer position over the strip.</summary>
public static class TabReorder
{
    /// <summary>
    /// The index the dragged tab takes: the number of the other tabs whose centre is left of <paramref name="pointerX"/>.
    /// Tabs have different widths and shrink to fit, so comparing with centres (not edges) keeps a move stable: once the
    /// dragged tab has jumped over a neighbour, that neighbour's centre has shifted away from the pointer by the dragged
    /// tab's width and the pointer does not flip it back.
    /// </summary>
    public static int TargetIndex(IReadOnlyList<(double Left, double Width)> tabs, int dragged, double pointerX)
    {
        var index = 0;
        for (var i = 0; i < tabs.Count; i++)
        {
            if (i == dragged) continue;
            if (tabs[i].Left + tabs[i].Width / 2 < pointerX) index++;
        }
        return index;
    }
}
