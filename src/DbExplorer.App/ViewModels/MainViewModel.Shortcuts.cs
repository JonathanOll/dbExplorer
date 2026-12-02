using DbExplorer.App.Settings;
using DbExplorer.App.Views;

namespace DbExplorer.App.ViewModels;

public partial class MainViewModel
{
    /// <summary>The "No match" sentence of the navigator. It names the key of "search every cached table" only while it has one.</summary>
    public string NoMatchText => "Nothing in the navigator contains that text. Tables are searched in the connections you opened"
        + KeyHint.ThenPress("go.table-anywhere", " to search every cached table");

    /// <summary>The shortcuts of the welcome page, with the keys in force (a cached list: cheap to read on every rebind).</summary>
    public IReadOnlyList<ShortcutItem> ShortcutHighlights => ShortcutCatalog.Highlights;

    // The texts above are read once per binding: they repaint when the key bindings change. The handler holds the view model
    // weakly, so a view model dropped before the service (the service lives as long as the settings) is not kept alive.
    private void WatchShortcuts()
    {
        var service = KeyBindingService.Current;
        var self = new WeakReference<MainViewModel>(this);
        Action? onChanged = null;
        onChanged = () =>
        {
            if (self.TryGetTarget(out var main))
            {
                main.OnPropertyChanged(nameof(NoMatchText));
                main.OnPropertyChanged(nameof(ShortcutHighlights));
            }
            else service.Changed -= onChanged;
        };
        service.Changed += onChanged;
    }
}
