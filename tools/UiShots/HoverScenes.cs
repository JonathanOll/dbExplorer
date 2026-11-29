using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Views;

namespace UiShots;

/// <summary>The hover card of the script editor on a table name: its columns, types, key and foreign-key targets.</summary>
internal static partial class Scenes
{
    private static async Task<Window?> ScriptHover(Demo d)
    {
        await Open(d);
        await OpenTable(d, "customers");   // the schema is loaded: the card has something to tell
        var script = d.Main.NewScript()!;
        script.Text = "SELECT o.id, o.total, c.name\nFROM orders o\nJOIN customers c ON c.id = o.customer_id\nWHERE o.status <> 'open'\nORDER BY o.total DESC;";
        d.Window.Show();
        Pump();
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<ScriptTabView>().First();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        Pump();
        if (!view.ShowHoverAt(script.Text.IndexOf("orders", StringComparison.Ordinal) + 2))
            throw new InvalidOperationException("no hover card on the table name");
        await Settle();
        if (view.OpenHoverCard is { } card && TopLevel.GetTopLevel(card) is { } host) Overlays.Add(host);
        return null;
    }
}
