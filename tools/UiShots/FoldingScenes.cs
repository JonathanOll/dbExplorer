using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Views;

namespace UiShots;

/// <summary>
/// Code folding and the overview ruler: a comment run and a CASE folded into their "… N lines" pills, the chevrons of the
/// open ranges as the pointer over the editor shows them, the run marks and the caret statement on the ruler.
/// </summary>
internal static partial class Scenes
{
    private static async Task<Window?> ScriptFolding(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = """
            -- Revenue per customer
            -- the total of their orders, and a tier
            -- from that total
            WITH revenue AS (
                SELECT customer_id,
                       sum(total) AS total
                FROM orders
                GROUP BY customer_id
            )
            SELECT c.name,
                   r.total,
                   CASE
                       WHEN r.total > 1000 THEN 'gold'
                       WHEN r.total > 500 THEN 'silver'
                       ELSE 'bronze'
                   END AS tier
            FROM revenue r
            JOIN customers c ON c.id = r.customer_id
            ORDER BY r.total DESC;

            SELECT count(*) AS orders
            FROM orders;

            SELECT missing_column FROM orders;
            """;
        d.Window.Show();
        Pump();
        await script.RunScriptAsync();
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<ScriptTabView>().First();
        var editor = view.FindControl<TextEditor>("Editor")!;
        view.UpdateFoldsNow();
        editor.TextArea.Focus();
        editor.CaretOffset = 0;
        view.FoldAtCaret();   // the comment run
        editor.CaretOffset = script.Text.IndexOf("CASE", StringComparison.Ordinal);
        view.FoldAtCaret();   // the CASE ... END
        script.SelectedResultTab = script.Results[0];
        editor.CaretOffset = script.Text.IndexOf("count(*)", StringComparison.Ordinal);
        script.RefreshCaretStatementNow();
        foreach (var margin in editor.TextArea.LeftMargins.OfType<FoldMargin>()) margin.ShowOpen = true;   // as with the pointer over the editor
        view.RefreshRuler();
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }
}
