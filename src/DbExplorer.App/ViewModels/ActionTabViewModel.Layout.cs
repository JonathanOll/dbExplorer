using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>The tiles of an action tab: their order, width and folded SQL, which the file keeps.</summary>
public sealed partial class ActionTabViewModel
{
    // What the file holds; null for a tab without a file.
    private List<(ActionCard Action, TileWidth Width, bool Sql)>? _savedLayout;

    /// <summary>The tiles differ from the file.</summary>
    public bool IsLayoutDirty => _savedLayout is { } saved && !saved.SequenceEqual(Layout());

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

    private List<(ActionCard Action, TileWidth Width, bool Sql)> Layout() =>
        Cards.Select(c => (Key(c.Source), c.Width, c.IsSqlVisible)).ToList();

    // What makes two tiles the same one: a connection renamed since the file was written is not a layout change.
    private static ActionCard Key(ActionCard action) => action with { ConnectionName = "", Width = null, ShowSql = false };

    private void WatchLayout(ActionRestore? restore)
    {
        if (FilePath is not null)
        {
            // A restored tab is compared with the file as it is now; an unreadable file leaves it unsaved.
            var width = TileWidths.Default(restore?.Saved?.Actions.Count ?? 0);
            _savedLayout = restore is null ? Layout()
                : restore.Saved?.Actions.Select(a => (Key(a), a.Width ?? width, a.ShowSql)).ToList() ?? [];
        }
        foreach (var card in Cards) card.PropertyChanged += OnCardChanged;
        Cards.CollectionChanged += (_, _) => OnLayoutChanged();
    }

    private void OnCardChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ActionCardViewModel.Width) or nameof(ActionCardViewModel.IsSqlVisible):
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
        SchedulePersist();
    }
}
