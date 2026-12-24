using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DbExplorer.App.ViewModels;

/// <summary>The tabs of one window (the main one or a floating one) and the one on screen there.</summary>
public sealed class TabGroup(Action<TabViewModel> picked) : ObservableObject
{
    public ObservableCollection<TabViewModel> Tabs { get; } = new();

    private TabViewModel? _selection;

    /// <summary>The tab on screen; stays while another window has the keyboard.</summary>
    public TabViewModel? Selection
    {
        get => _selection;
        set
        {
            // The tab control pushes null (or a tab that just left) while its items change: not a choice of the user.
            if (value is null || !Tabs.Contains(value)) return;
            SetProperty(ref _selection, value);
            picked(value);
        }
    }

    /// <summary>Records the tab on screen without making it the active one.</summary>
    internal void Show(TabViewModel? tab) => SetProperty(ref _selection, tab, nameof(Selection));
}
