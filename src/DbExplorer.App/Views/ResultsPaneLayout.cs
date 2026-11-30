namespace DbExplorer.App.Views;

/// <summary>
/// The share of a script tab's area that the results pane takes (editor above, results below). One value for every tab:
/// a drag on the splitter changes it, a tab that opens starts from it, and it is saved with the window placement so the
/// next launch comes back to it. Null: nothing chosen yet, the layout keeps its default proportions.
/// </summary>
public static class ResultsPaneLayout
{
    public const double MinShare = 0.1;
    public const double MaxShare = 0.9;

    public static double? Share { get; set; }

    /// <summary>A share that is a real number in range, else null (a hand-edited or corrupt file must not break the layout).</summary>
    public static double? Valid(double? share) =>
        share is { } s && s >= MinShare && s <= MaxShare ? s : null;   // also rejects NaN
}
