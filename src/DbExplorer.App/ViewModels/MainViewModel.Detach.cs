using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.Input;

namespace DbExplorer.App.ViewModels;

// Floating windows. Tabs stays the list of everything that is open (session, exit prompts, search); every tab of it is in
// exactly one group: the main window's (Docked, in the order of Tabs) or a floating one (FloatingGroups). ActiveTab is the
// tab of the window the user is in, so every command keeps working on it.
public partial class MainViewModel
{
    private TabGroup? _docked;

    /// <summary>The tabs of the main window.</summary>
    public TabGroup Docked => _docked ??= new TabGroup(tab => ActiveTab = tab);

    /// <summary>One group per floating window.</summary>
    public ObservableCollection<TabGroup> FloatingGroups { get; } = new();

    public ObservableCollection<TabViewModel> DockedTabs => Docked.Tabs;

    public TabViewModel? DockedSelection => Docked.Selection;

    public bool IsFloating(TabViewModel? tab) => tab is not null && FloatingGroups.Any(g => g.Tabs.Contains(tab));

    /// <summary>The group showing the tab; the main window's for a tab that is nowhere.</summary>
    public TabGroup GroupOf(TabViewModel? tab) => FloatingGroups.FirstOrDefault(g => tab is not null && g.Tabs.Contains(tab)) ?? Docked;

    /// <summary>The user is back in the main window: its tab is the one commands act on.</summary>
    public void ActivateDocked() => ActiveTab = Docked.Selection;

    /// <summary>Stages the cell edit in progress of the tab's view before a command moves it; false refuses the move.</summary>
    public Func<TabViewModel, bool>? CommitBeforeMove { get; set; }

    private bool CanDetach(TabViewModel? tab) => tab is not null && Tabs.Contains(tab) && (GroupOf(tab) == Docked || GroupOf(tab).Tabs.Count > 1);

    /// <summary>Moves an open tab to a new floating window.</summary>
    [RelayCommand(CanExecute = nameof(CanDetach))]
    public void DetachTab(TabViewModel? tab)
    {
        if (!CanDetach(tab) || CommitBeforeMove?.Invoke(tab!) == false) return;
        Take(tab!);
        var group = new TabGroup(t => ActiveTab = t);
        group.Tabs.Add(tab!);
        group.Show(tab);
        FloatingGroups.Add(group);
        Landed(tab!);
    }

    /// <summary>Brings a floating tab back to the main window, at its old place among the others.</summary>
    [RelayCommand(CanExecute = nameof(IsFloating))]
    public void DockTab(TabViewModel? tab)
    {
        if (!IsFloating(tab) || CommitBeforeMove?.Invoke(tab!) == false) return;
        MoveToGroup(tab!, Docked, DockedIndexOf(tab!));
    }

    /// <summary>Puts the tab in <paramref name="target"/> at <paramref name="index"/> (clamped): another window, or a new place in its own.</summary>
    public void MoveToGroup(TabViewModel tab, TabGroup target, int index)
    {
        if (!Tabs.Contains(tab)) return;
        var source = GroupOf(tab);
        if (source == target)
        {
            if (source == Docked)
            {
                if (index >= 0 && index < Docked.Tabs.Count) MoveTab(tab, Tabs.IndexOf(Docked.Tabs[index]));
            }
            else
            {
                Reorder(source, tab, index);
            }
            return;
        }
        if (target != Docked && !FloatingGroups.Contains(target)) return;

        Take(tab);
        index = Math.Clamp(index, 0, target.Tabs.Count);
        target.Tabs.Insert(index, tab);
        if (target == Docked) FollowDockedOrder(tab, index);
        target.Show(tab);
        Landed(tab);
    }

    private void Landed(TabViewModel tab)
    {
        ActiveTab = tab;
        DetachTabCommand.NotifyCanExecuteChanged();
        DockTabCommand.NotifyCanExecuteChanged();
    }

    // Out of its group; a floating group left empty goes, and its window with it.
    private void Take(TabViewModel tab)
    {
        var group = GroupOf(tab);
        group.Tabs.Remove(tab);
        if (group != Docked && group.Tabs.Count == 0) FloatingGroups.Remove(group);
        else Repair(group);
    }

    // A move inside a floating group. The tab control selects a neighbour when the selected item moves: the others move
    // across it instead.
    private static void Reorder(TabGroup group, TabViewModel tab, int index)
    {
        var from = group.Tabs.IndexOf(tab);
        var to = Math.Clamp(index, 0, group.Tabs.Count - 1);
        if (from < 0 || from == to) return;
        if (!ReferenceEquals(group.Selection, tab)) group.Tabs.Move(from, to);
        else if (to > from) for (var i = from + 1; i <= to; i++) group.Tabs.Move(i, i - 1);
        else for (var i = from - 1; i >= to; i--) group.Tabs.Move(i, i + 1);
    }

    // Tabs keeps the order of the main window's strip, which is what the session saves.
    private void FollowDockedOrder(TabViewModel tab, int index)
    {
        var from = Tabs.IndexOf(tab);
        int to;
        if (index + 1 < Docked.Tabs.Count)
        {
            to = Tabs.IndexOf(Docked.Tabs[index + 1]);
            if (from < to) to--;
        }
        else if (index > 0)
        {
            to = Tabs.IndexOf(Docked.Tabs[index - 1]);
            if (from > to) to++;
        }
        else
        {
            return;
        }
        if (from != to) Tabs.Move(from, to);
    }

    private int DockedIndexOf(TabViewModel tab) => Tabs.TakeWhile(t => !ReferenceEquals(t, tab)).Count(t => !IsFloating(t));

    private void Repair(TabGroup group)
    {
        if (group.Selection is not null && group.Tabs.Contains(group.Selection)) return;
        group.Show(_activationHistory.LastOrDefault(group.Tabs.Contains) ?? group.Tabs.FirstOrDefault());
    }

    private void WatchDetach()
    {
        Tabs.CollectionChanged += (_, e) =>
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    foreach (TabViewModel tab in e.NewItems!) Docked.Tabs.Insert(DockedIndexOf(tab), tab);
                    break;
                case NotifyCollectionChangedAction.Remove:
                    foreach (TabViewModel tab in e.OldItems!) Take(tab);
                    break;
                case NotifyCollectionChangedAction.Move:
                    var moved = (TabViewModel)e.NewItems![0]!;
                    var from = Docked.Tabs.IndexOf(moved);
                    if (from >= 0 && DockedIndexOf(moved) is var to && to != from) Docked.Tabs.Move(from, to);
                    break;
                default:
                    FloatingGroups.Clear();
                    Docked.Tabs.Clear();
                    foreach (var tab in Tabs) Docked.Tabs.Add(tab);
                    Repair(Docked);
                    break;
            }
        };
        Docked.Tabs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmptyState));
    }
}
