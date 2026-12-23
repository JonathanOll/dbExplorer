using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DbExplorer.App.Settings;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Views;

/// <summary>
/// Autocomplete of the WHERE box: a list under it, opened by typing a name or a '.', or by the Complete shortcut. The box keeps the
/// focus; Up and Down move, Enter or Tab accept, Esc closes. With the list closed, Enter applies the filters (handled here
/// and not by a key binding, which would run before the list could take the key).
/// </summary>
public partial class TableTabView
{
    private Popup? _wherePopup;
    private ListBox? _whereList;
    private IReadOnlyList<CompletionItem> _whereItems = [];

    internal bool IsWhereCompletionOpen => _wherePopup?.IsOpen == true;

    /// <summary>The top level the list is drawn in (the screenshot tool paints it over the window).</summary>
    internal TopLevel? WhereCompletionHost => IsWhereCompletionOpen ? TopLevel.GetTopLevel(_whereList) : null;

    private void InitWhereCompletion()
    {
        WhereBox.AddHandler(KeyDownEvent, OnWhereKeyDown, RoutingStrategies.Tunnel);
        WhereBox.AddHandler(TextInputEvent, OnWhereTextInput, RoutingStrategies.Tunnel);
        WhereBox.LostFocus += (_, _) => CloseWhereCompletion();
        DataContextChanged += (_, _) => CloseWhereCompletion();
        DetachedFromVisualTree += (_, _) => CloseWhereCompletion();
    }

    // Posted: the box has not written the text yet.
    private void OnWhereTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Text is not { Length: > 0 } text) return;
        var last = text[^1];
        if (char.IsLetterOrDigit(last) || last is '_' or '.' or '"' or '[' or '`')
            Dispatcher.UIThread.Post(() => ShowWhereCompletion(explicitly: false), DispatcherPriority.Background);
        else
            CloseWhereCompletion();
    }

    private void OnWhereKeyDown(object? sender, KeyEventArgs e)
    {
        // The key the user chose for "Complete" in the script editor.
        if (KeyBindingService.Current.Resolve(ShortcutScope.ScriptEditor, e.Key, e.KeyModifiers) == "script.complete")
        {
            e.Handled = true;
            ShowWhereCompletion(explicitly: true);
        }
        else if (IsWhereCompletionOpen && e.KeyModifiers == KeyModifiers.None && _whereList is { } list)
        {
            switch (e.Key)
            {
                case Key.Down or Key.Up:
                    var count = _whereItems.Count;
                    list.SelectedIndex = (list.SelectedIndex + (e.Key == Key.Down ? 1 : count - 1)) % count;
                    list.ScrollIntoView(list.SelectedIndex);
                    e.Handled = true;
                    break;
                case Key.Enter or Key.Tab:
                    AcceptWhereCompletion();
                    e.Handled = true;
                    break;
                case Key.Escape:
                    CloseWhereCompletion();
                    e.Handled = true;
                    break;
                case Key.Back:
                    Dispatcher.UIThread.Post(() => ShowWhereCompletion(explicitly: false), DispatcherPriority.Background);
                    break;
                case Key.Left or Key.Right or Key.Home or Key.End:
                    CloseWhereCompletion();
                    break;
            }
        }
        else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && ViewModel is { } vm)
        {
            e.Handled = true;
            if (vm.ApplyFiltersCommand.CanExecute(null)) vm.ApplyFiltersCommand.Execute(null);
        }
    }

    private void ShowWhereCompletion(bool explicitly)
    {
        if (ViewModel is not { } vm || !WhereBox.IsFocused) return;
        var text = WhereBox.Text ?? "";
        var caret = Math.Clamp(WhereBox.CaretIndex, 0, text.Length);
        var items = vm.CompleteWhere(text, caret);
        // Opened by typing: not for an empty word (but after a '.'), and not for a word already complete, so Enter applies.
        if (items.Count > 0 && !explicitly)
        {
            var typed = text[items[0].ReplaceStart..caret];
            if (typed.Length == 0 ? caret == 0 || text[caret - 1] != '.' : string.Equals(typed, items[0].Text, StringComparison.OrdinalIgnoreCase))
                items = [];
        }
        if (items.Count == 0)
        {
            CloseWhereCompletion();
            return;
        }

        EnsureWhereCompletionPopup();
        _whereItems = items;
        _whereList!.ItemsSource = items.Select(i => new SqlCompletionData(i).Content).ToList();
        _whereList.SelectedIndex = 0;
        _wherePopup!.IsOpen = true;
    }

    private void EnsureWhereCompletionPopup()
    {
        if (_wherePopup is not null) return;
        ScriptTabView.EnsureCompletionStyles();
        _whereList = new ListBox { Focusable = false };
        _whereList.Classes.Add("cmpList");
        _whereList.PointerReleased += (_, _) => AcceptWhereCompletion();
        var card = new Border { Child = _whereList };
        card.Classes.Add("cmpPopup");
        _wherePopup = new Popup
        {
            PlacementTarget = WhereBox,
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            IsLightDismissEnabled = false,
            Child = card,
        };
        LogicalChildren.Add(_wherePopup);
    }

    private void AcceptWhereCompletion()
    {
        if (!IsWhereCompletionOpen || _whereList is not { SelectedIndex: >= 0 and var index } || index >= _whereItems.Count) return;
        var item = _whereItems[index];
        var text = WhereBox.Text ?? "";
        var end = Math.Min(text.Length, item.ReplaceStart + item.ReplaceLength);
        CloseWhereCompletion();
        WhereBox.Text = text[..item.ReplaceStart] + item.Text + text[end..];
        WhereBox.CaretIndex = item.ReplaceStart + item.Text.Length;
    }

    private void CloseWhereCompletion()
    {
        if (_wherePopup is not null) _wherePopup.IsOpen = false;
    }
}
