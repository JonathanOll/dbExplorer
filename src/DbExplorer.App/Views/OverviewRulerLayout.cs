namespace DbExplorer.App.Views;

/// <summary>What a mark of the overview ruler stands for; the later kinds are drawn over the earlier ones.</summary>
public enum RulerMarkKind : byte
{
    /// <summary>Another place the identifier at the caret appears.</summary>
    Occurrence,

    /// <summary>A match of the find panel.</summary>
    SearchMatch,

    /// <summary>One of several cursors.</summary>
    Cursor,

    /// <summary>The statement Ctrl+Enter would run.</summary>
    CaretStatement,

    /// <summary>A statement of the last run that worked.</summary>
    RunOk,

    /// <summary>A statement of the last run that failed.</summary>
    RunError,

    /// <summary>The token a failed statement points at (the wavy underline).</summary>
    ErrorPosition,
}

/// <summary>A mark on document lines (1-based, inclusive).</summary>
public readonly record struct RulerMark(int FirstLine, int LastLine, RulerMarkKind Kind);

/// <summary>A mark placed on the ruler, in pixels from its top.</summary>
public readonly record struct RulerBar(double Top, double Height, RulerMarkKind Kind);

/// <summary>
/// Where the marks of the overview ruler go. The ruler stands for the whole document height (folded lines take no room), or
/// for the viewport when the document is shorter, so a mark sits beside its line when everything fits on screen.
/// </summary>
public static class OverviewRulerLayout
{
    /// <summary>A mark is never thinner than this, so a one-line mark of a long script stays visible.</summary>
    public const double MinBarHeight = 3;

    /// <summary>
    /// The bars of <paramref name="marks"/>, sorted by kind then top. <paramref name="lineTop"/> gives the visual top of a line
    /// in the document (line <paramref name="lineCount"/> + 1 is the document height). Bars of one kind that touch are merged.
    /// </summary>
    public static IReadOnlyList<RulerBar> Layout(IEnumerable<RulerMark> marks, Func<int, double> lineTop, int lineCount,
        double documentHeight, double viewportHeight, double rulerHeight)
    {
        if (rulerHeight <= 0 || lineCount <= 0) return [];
        var scale = Scale(documentHeight, viewportHeight, rulerHeight);
        var bars = new List<RulerBar>();
        foreach (var mark in marks)
        {
            var first = Math.Clamp(mark.FirstLine, 1, lineCount);
            var last = Math.Clamp(mark.LastLine, first, lineCount);
            var top = lineTop(first) * scale;
            var bottom = (last == lineCount ? documentHeight : lineTop(last + 1)) * scale;
            var height = Math.Max(MinBarHeight, bottom - top);
            top = Math.Clamp(top, 0, Math.Max(0, rulerHeight - height));
            bars.Add(new RulerBar(top, Math.Min(height, rulerHeight), mark.Kind));
        }
        bars.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : a.Top.CompareTo(b.Top));

        var merged = new List<RulerBar>(bars.Count);
        foreach (var bar in bars)
        {
            if (merged.Count > 0 && merged[^1] is var previous && previous.Kind == bar.Kind && bar.Top <= previous.Top + previous.Height + 0.5)
                merged[^1] = previous with { Height = Math.Max(previous.Height, bar.Top + bar.Height - previous.Top) };
            else
                merged.Add(bar);
        }
        return merged;
    }

    /// <summary>The visual top (in the document) of the point <paramref name="y"/> pixels down the ruler: where a click scrolls to.</summary>
    public static double DocumentTopAt(double y, double documentHeight, double viewportHeight, double rulerHeight)
    {
        if (rulerHeight <= 0) return 0;
        var top = Math.Clamp(y, 0, rulerHeight) / Scale(documentHeight, viewportHeight, rulerHeight);
        return Math.Clamp(top, 0, Math.Max(0, documentHeight));
    }

    private static double Scale(double documentHeight, double viewportHeight, double rulerHeight) =>
        rulerHeight / Math.Max(1, Math.Max(documentHeight, viewportHeight));
}
