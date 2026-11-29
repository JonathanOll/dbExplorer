using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Views;

namespace UiShots;

/// <summary>
/// The autocomplete of the script editor with its detail pane: the ON conditions of a join, the whole joins after JOIN.
/// The list and the pane are popups (their own top levels): <see cref="Scenes.Overlays"/> has them painted over the window.
/// </summary>
internal static partial class Scenes
{
    /// <param name="textWithCaret">The script; '|' marks the caret.</param>
    /// <param name="down">Which item is selected (its detail pane shows).</param>
    private static async Task<Window?> CompletionScene(Demo d, string textWithCaret, int down = 0)
    {
        await Open(d);
        await OpenTable(d, "customers");
        var script = d.Main.NewScript()!;
        var caret = textWithCaret.IndexOf('|');
        var text = textWithCaret.Remove(caret, 1);
        script.Text = text;
        d.Window.Show();
        Pump();
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<ScriptTabView>().First();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        editor.CaretOffset = caret;
        Pump();
        view.ShowCompletion();
        await Settle();
        var completion = view.OpenCompletion ?? throw new InvalidOperationException("the completion list did not open");
        var list = completion.CompletionList;
        list.SelectedItem = list.CompletionData[Math.Min(down, list.CompletionData.Count - 1)];
        await Settle();
        if (TopLevel.GetTopLevel(list) is { } listHost) Overlays.Add(listHost);
        var pane = completion.GetLogicalDescendants().OfType<ContentControl>().FirstOrDefault(c => c.Classes.Contains("ToolTip"));
        if (pane is not null && TopLevel.GetTopLevel(pane) is { } paneHost && !Overlays.Contains(paneHost)) Overlays.Add(paneHost);
        return null;
    }
}
