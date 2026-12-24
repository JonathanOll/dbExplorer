using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.Input;

namespace DbExplorer.App.ViewModels;

// Tabs moved to a window of their own. Tabs stays the list of everything that is open (session, exit prompts, search);
// DockedTabs is what the main window's strip shows and DetachedTabs has one window each. ActiveTab is the tab of the window
// the user is in, so every command keeps working on it.
public partial class MainViewModel
{
    /// <summary>The open tabs of the main window, in the order of <see cref="Tabs"/>.</summary>
    public ObservableCollection<TabViewModel> DockedTabs { get; } = new();

    /// <summary>The open tabs that are in a window of their own.</summary>
    public ObservableCollection<TabViewModel> DetachedTabs { get; } = new();

    private TabViewModel? _dockedSelection;

    /// <summary>The tab on screen in the main window; stays there while a detached window has the keyboard.</summary>
    public TabViewModel? DockedSelection
    {
        get => _dockedSelection;
        set
        {
            // The tab control pushes null (or a tab that just left) while its items change: not a choice of the user.
            if (value is null || !DockedTabs.Contains(value)) return;
            SetProperty(ref _dockedSelection, value);
            ActiveTab = value;
        }
    }

    /// <summary>The user is back in the main window: its tab is the one commands act on.</summary>
    public void ActivateDocked() => ActiveTab = _dockedSelection;

    /// <summary>Moves an open tab to a window of its own.</summary>
    [RelayCommand]
    public void DetachTab(TabViewModel? tab)
    {
        if (tab is null || !DockedTabs.Contains(tab)) return;
        DockedTabs.Remove(tab);
        RepairDockedSelection();
        DetachedTabs.Add(tab);
        ActiveTab = tab;
    }

    /// <summary>Brings a detached tab back to the strip of the main window, at its old place among the others.</summary>
    [RelayCommand]
    public void DockTab(TabViewModel? tab)
    {
        if (tab is null || !DetachedTabs.Remove(tab)) return;
        DockedTabs.Insert(DockedIndexOf(tab), tab);
        DockedSelection = tab;
    }

    private int DockedIndexOf(TabViewModel tab) => Tabs.TakeWhile(t => !ReferenceEquals(t, tab)).Count(t => !DetachedTabs.Contains(t));

    private void RepairDockedSelection()
    {
        if (_dockedSelection is not null && DockedTabs.Contains(_dockedSelection)) return;
        var next = _activationHistory.LastOrDefault(DockedTabs.Contains) ?? DockedTabs.FirstOrDefault();
        SetProperty(ref _dockedSelection, next, nameof(DockedSelection));
    }

    private void WatchDetach()
    {
        Tabs.CollectionChanged += (_, e) =>
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    foreach (TabViewModel tab in e.NewItems!) DockedTabs.Insert(DockedIndexOf(tab), tab);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    foreach (TabViewModel tab in e.OldItems!)
                        if (!DetachedTabs.Remove(tab)) DockedTabs.Remove(tab);
                    RepairDockedSelection();
                    break;
                case NotifyCollectionChangedAction.Move:
                    var moved = (TabViewModel)e.NewItems![0]!;
                    var from = DockedTabs.IndexOf(moved);
                    if (from >= 0 && DockedIndexOf(moved) is var to && to != from) DockedTabs.Move(from, to);
                    break;
                default:
                    DetachedTabs.Clear();
                    DockedTabs.Clear();
                    foreach (var tab in Tabs) DockedTabs.Add(tab);
                    RepairDockedSelection();
                    break;
            }
        };
        DockedTabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmptyState));
    }
}
