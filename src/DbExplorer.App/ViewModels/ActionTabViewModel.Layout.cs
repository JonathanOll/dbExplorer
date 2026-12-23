using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>The tiles of an action tab: their order, size, folded SQL and minimised state, which the file keeps.</summary>
public sealed partial class ActionTabViewModel
{
    // What the file holds; null for a tab without a file.
    private List<(ActionCard Action, TileWidth Width, bool Sql, int? Height, bool Minimised)>? _savedLayout;

    private string _savedTitle = "";

    /// <summary>The tiles differ from the file: their layout, or what Claude changed in them.</summary>
    public bool IsLayoutDirty => _savedLayout is { } saved && (_savedTitle != _sheetTitle || !saved.SequenceEqual(Layout()));

    public bool AllSqlShown => Cards.All(c => c.IsSqlVisible);

    public string SqlToggleText => AllSqlShown ? "Hide all SQL" : "Show all SQL";

    /// <summary>The tile taking the whole tab, if any.</summary>
    public ActionCardViewModel? Enlarged => Cards.FirstOrDefault(c => c.IsEnlarged);

    /// <summary>Puts a tile at a position (clamped). Its runs and results are untouched.</summary>
    public void Move(ActionCardViewModel card, int index)
    {
        var from = Cards.IndexOf(card);
        index = Math.Clamp(index, 0, Cards.Count - 1);
        if (from >= 0 && from != index) Cards.Move(from, index);
    }

    public void MoveBy(ActionCardViewModel card, int delta) => Move(card, Cards.IndexOf(card) + delta);

    /// <summary>Back to all the tiles.</summary>
    public void RestoreTiles()
    {
        foreach (var card in Cards) card.IsEnlarged = false;
    }

    [RelayCommand]
    private void ToggleAllSql()
    {
        var show = !AllSqlShown;
        foreach (var card in Cards) card.IsSqlVisible = show;
    }

    public bool AllMinimised => Cards.All(c => c.IsMinimised);

    public string MinimiseToggleText => AllMinimised ? "Restore all" : "Minimise all";

    [RelayCommand]
    private void ToggleAllMinimised()
    {
        var minimise = !AllMinimised;
        foreach (var card in Cards) card.IsMinimised = minimise;
    }

    private List<(ActionCard Action, TileWidth Width, bool Sql, int? Height, bool Minimised)> Layout() =>
        Cards.Select(c => (Key(c.Source), c.Width, c.IsSqlVisible, c.TileHeight, c.IsMinimised)).ToList();

    /// <summary>Back to automatic: the width chosen from the number of tiles, the height from the content.</summary>
    public void ResetSize(ActionCardViewModel card, bool width, bool height)
    {
        if (width) card.Width = TileWidths.Default(Cards.Count);
        if (height) card.TileHeight = null;
    }

    // What makes two tiles the same one: a connection renamed since the file was written is not a layout change.
    private static ActionCard Key(ActionCard action) => action with { ConnectionName = "", Width = null, ShowSql = false, Height = null, Minimised = false };

    private void WatchLayout(ActionRestore? restore)
    {
        if (FilePath is not null)
        {
            // A restored tab is compared with the file as it is now; an unreadable file leaves it unsaved.
            var width = TileWidths.Default(restore?.Saved?.Actions.Count ?? 0);
            _savedTitle = restore is null ? _sheetTitle : restore.Saved?.Title ?? "";
            _savedLayout = restore is null ? Layout()
                : restore.Saved?.Actions.Select(a => (Key(a), a.Width ?? width, a.ShowSql, a.Height, a.Minimised)).ToList() ?? [];
        }
        foreach (var card in Cards) card.PropertyChanged += OnCardChanged;
        Cards.CollectionChanged += (_, e) =>
        {
            if (e.Action != NotifyCollectionChangedAction.Move)
            {
                foreach (ActionCardViewModel card in e.OldItems ?? Array.Empty<object>()) card.PropertyChanged -= OnCardChanged;
                foreach (ActionCardViewModel card in e.NewItems ?? Array.Empty<object>()) card.PropertyChanged += OnCardChanged;
            }
            OnLayoutChanged();
        };
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ActionCardViewModel.Width) or nameof(ActionCardViewModel.IsSqlVisible) or nameof(ActionCardViewModel.TileHeight)
                or nameof(ActionCardViewModel.IsMinimised):
                OnLayoutChanged();
                break;
            case nameof(ActionCardViewModel.IsEnlarged):
                if (sender is ActionCardViewModel { IsEnlarged: true } one)
                    foreach (var other in Cards.Where(c => c != one)) other.IsEnlarged = false;
                OnPropertyChanged(nameof(Enlarged));
                break;
        }
    }

    private void OnLayoutChanged()
    {
        OnPropertyChanged(nameof(IsLayoutDirty));
        OnPropertyChanged(nameof(HasUnsavedWork));
        OnPropertyChanged(nameof(AllSqlShown));
        OnPropertyChanged(nameof(SqlToggleText));
        OnPropertyChanged(nameof(AllMinimised));
        OnPropertyChanged(nameof(MinimiseToggleText));
        SchedulePersist();
    }
}
