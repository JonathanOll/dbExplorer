using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>The signature card of the script editor: opens on '(', follows ',', closes on ')' and Esc.</summary>
public class ScriptSignatureHelpViewTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private async Task<(Window Window, ScriptTabView View, TextEditor Editor)> Open(string text)
    {
        var tab = await _t.NewTab(text, true);
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        var editor = view.FindControl<TextEditor>("Editor")!;
        editor.TextArea.Focus();
        Pump();
        editor.CaretOffset = editor.Text.Length;
        return (window, view, editor);
    }

    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Type(Window window, string text)
    {
        foreach (var c in text)
        {
            window.KeyTextInput(c.ToString());
            Pump();
        }
    }

    [AvaloniaFact]
    public async Task OpensOnParen_FollowsCommas_ClosesOnCloseParen()
    {
        var (window, view, editor) = await Open("SELECT round");

        Type(window, "(");
        var hint = view.SignatureShown;
        Assert.NotNull(hint);
        Assert.Equal("ROUND(", hint.Head);
        Assert.Equal(0, hint.Current);

        // On the first line there is no room above inside the editor: the card goes below the line, never over the toolbar.
        var editorTop = editor.TextArea.TextView.TranslatePoint(default, view)!.Value.Y;
        Assert.True(view.OpenSignature!.PlacementRect!.Value.Y >= editorTop);

        Type(window, "1.5, ");
        Assert.Equal(1, view.SignatureShown?.Current);

        Type(window, "2)");
        Assert.Null(view.SignatureShown);
        Assert.StartsWith("SELECT round(1.5, 2)", editor.Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Escape_ClosesTheCard()
    {
        var (window, view, _) = await Open("SELECT round");
        Type(window, "(");
        Assert.NotNull(view.SignatureShown);

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Pump();

        Assert.Null(view.SignatureShown);
        window.Close();
    }

    [AvaloniaFact]
    public async Task UnknownFunction_ShowsNoCard()
    {
        var (window, view, _) = await Open("SELECT nope");
        Type(window, "(");
        Assert.Null(view.SignatureShown);
        window.Close();
    }
}
