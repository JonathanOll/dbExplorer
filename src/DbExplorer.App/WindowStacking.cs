using Avalonia.Controls;
using DbExplorer.App.Views;

namespace DbExplorer.App;

internal static class WindowStacking
{
    /// <summary>
    /// The window a dialog of <paramref name="main"/> must be a child of: the one showing the active tab (it may be
    /// detached), then its topmost dialog (as a sibling of an open dialog, the new one would leave it usable).
    /// </summary>
    public static Window Front(this Window main)
    {
        var top = main is MainWindow window ? window.FrontWindow() : main;
        while (top.OwnedWindows.LastOrDefault(w => w.IsVisible) is { } child) top = child;
        return top;
    }
}
