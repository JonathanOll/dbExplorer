using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Views;

namespace UiShots;

/// <summary>Several cursors in the script editor: Ctrl+F3 three times on a table alias, the badge at the bottom right.</summary>
internal static partial class Scenes
{
    private static async Task<Window?> ScriptMultiCursor(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT o.id, o.total, c.name\nFROM orders o\nJOIN customers c ON c.id = o.customer_id\nWHERE o.status <> 'open'\nORDER BY o.total DESC;";
        d.Window.Show();
        Pump();
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<ScriptTabView>().First();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        editor.CaretOffset = script.Text.IndexOf("o.id", StringComparison.Ordinal);
        Pump();
        for (var i = 0; i < 3; i++) view.RunCursorCommand(ScriptKeyAction.SelectNextOccurrence);
        await Settle();
        await Task.Delay(100);
        editor.TextArea.Caret.Show();   // the shot catches the carets in their visible phase
        Pump();
        return null;
    }
}
