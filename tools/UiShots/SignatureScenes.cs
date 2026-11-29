using Avalonia.Controls;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Views;

namespace UiShots;

/// <summary>Signature help: the caret on the second argument of round(...), the card above the line with "digits" bold.</summary>
internal static partial class Scenes
{
    private static async Task<Window?> ScriptSignature(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT o.id, round(o.total, )\nFROM orders o\nWHERE o.status <> 'open';";
        d.Window.Show();
        Pump();
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<ScriptTabView>().First();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        editor.CaretOffset = script.Text.IndexOf(", )", StringComparison.Ordinal) + 2;
        Pump();
        view.UpdateSignature();
        await Settle();
        var card = view.OpenSignature?.Child ?? throw new InvalidOperationException("the signature card did not open");
        if (TopLevel.GetTopLevel(card) is { } host) Overlays.Add(host);
        await Task.Delay(100);
        editor.TextArea.Caret.Show();
        Pump();
        return null;
    }
}
