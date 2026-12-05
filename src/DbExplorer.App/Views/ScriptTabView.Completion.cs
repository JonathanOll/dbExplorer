using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using DbExplorer.App.Settings;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// Autocomplete of the script editor. The list is AvaloniaEdit's completion window, created the first time it is needed, over
/// the items of <see cref="SqlCompletion"/> (a pure function of the text, the caret and the schema already loaded: nothing is
/// ever queried while typing). It opens on Ctrl+Space (also after a '*' of a select list, to expand it), after a '.' that
/// follows a name, after a parameter's '@' or ':' (the script's parameters), and after the second letter of a word;
/// the as-you-type opening is skipped while a script runs and while text is selected. It shows one page of items (Settings >
/// Editor); scrolling to its bottom, or moving down past its last item, loads the next page.
/// </summary>
public partial class ScriptTabView
{
    private CompletionWindow? _completion;
    private static Application? s_styledApp;

    // The popup lives outside this view's visual tree: its look is added to the application once, on first use (lazy: startup stays lean).
    internal static void EnsureCompletionStyles()
    {
        if (Application.Current is not { } app || ReferenceEquals(s_styledApp, app)) return;
        s_styledApp = app;
        app.Styles.Add(new StyleInclude(new Uri("avares://DbExplorer/")) { Source = new Uri("avares://DbExplorer/Views/SqlCompletionStyles.axaml") });
    }

    private void InitCompletion()
    {
        Editor.TextArea.TextEntering += OnTextEntering;
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            // The list narrows itself on the caret move; once nothing matches any more it has nothing left to show.
            if (_completion is not null) Dispatcher.UIThread.Post(CloseWhenNothingMatches, DispatcherPriority.Background);
        };
        DetachedFromVisualTree += (_, _) => _completion?.Close();
        // Tunnel: before the list moves the selection (past the last item it would wrap to the first one).
        AddHandler(KeyDownEvent, OnCompletionKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>The completion window while it is open; null otherwise.</summary>
    internal CompletionWindow? OpenCompletion => _completion;

    // Anything but a letter, a digit or '_' ends the word: the list closes and nothing is accepted (Enter and Tab accept).
    private void OnTextEntering(object? sender, TextInputEventArgs e)
    {
        if (_completion is { } window && e.Text is { Length: > 0 } text && !IsIdentChar(text[0])) window.Close();
    }

    private void CloseWhenNothingMatches()
    {
        if (_completion is { CompletionList: { ListBox: not null, CurrentList: { Count: 0 } } } window) window.Close();
    }

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        if (e.Text is { } text) OpenCompletionAfterTyping(text);
    }

    // The as-you-type opening, after the editor (or the cursors) typed the text.
    private void OpenCompletionAfterTyping(string text)
    {
        if (_completion is not null || _vm is not { IsBusy: false } || Editor.SelectionLength > 0 || text.Length != 1) return;

        var caret = Editor.CaretOffset;
        var document = Editor.Document;
        if (text[0] == '.')
        {
            // Only a dot that follows a name: not a decimal point, not an ellipsis.
            if (caret >= 2 && (IsIdentChar(document.GetCharAt(caret - 2)) || document.GetCharAt(caret - 2) is '"' or ']' or '`')) ShowCompletion();
        }
        else if (IsIdentChar(text[0]))
        {
            var start = caret;
            while (start > 0 && IsIdentChar(document.GetCharAt(start - 1))) start--;
            if (caret - start >= 2) ShowCompletion();
        }
        // A parameter's sigil: the script's parameters, and nothing else (a ':' of a cast, an '@' with no parameter yet).
        else if (text[0] is '@' or ':') ShowCompletion(onlyParameters: true);
    }

    private static bool IsIdentChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    /// <summary>Opens the list at the caret; nothing happens when there is nothing to offer here.</summary>
    internal void ShowCompletion(bool onlyParameters = false)
    {
        // Several cursors: only when they all typed the same word (the accepted item then goes in at each of them).
        if (_vm is not { } vm || !CompletionFitsCursors()) return;
        _completion?.Close();

        var caret = Editor.CaretOffset;
        var limit = CompletionPageSize;
        var items = SqlCompletion.Complete(Editor.Text, caret, vm.CompletionSchema, vm.Connection.Kind, limit, snippets: true);
        if (items.Count == 0 || (onlyParameters && items[0].Kind != CompletionKind.Parameter)) return;
        _completionLimit = limit;
        _completionHasMore = items.Count >= limit;

        EnsureCompletionStyles();
        CompletionWindow? window = null;
        var document = Editor.Document;
        // A change outside the replaced range (the whole text rewritten by Format SQL, a reload) stretches that range over text
        // the user never typed: accepting would delete it. Subscribed before the window, to read the range as it was.
        void CloseOnForeignChange(object? sender, DocumentChangeEventArgs e)
        {
            if (window is null) return;
            // An edit at every cursor changes the text at the other cursors too: only the primary's range matters.
            if (!_applyingMulti && (e.Offset < window.StartOffset || e.Offset + e.RemovalLength > window.EndOffset)) window.Close();
            // What the user moved to, read before AvaloniaEdit moves the selection to the first item starting with the new text.
            else if (window.CompletionList is { SelectedItem: SqlCompletionData chosen, CompletionData: { Count: > 0 } data })
                _movedTo = ReferenceEquals(chosen, data[0]) ? null : chosen.Item;
        }
        // Typing or deleting inside the word asks SqlCompletion again (after AvaloniaEdit moved its range): the list keeps its ranking.
        void RefreshOnChange(object? sender, DocumentChangeEventArgs e)
        {
            if (window is not null) Dispatcher.UIThread.Post(() => RefreshCompletion(window), DispatcherPriority.Background);
        }
        document.Changing += CloseOnForeignChange;
        document.Changed += RefreshOnChange;
        window = new CompletionWindow(Editor.TextArea);
        // AvaloniaEdit's own filter would re-rank and drop the fuzzy and word-start matches; it only moves the selection now.
        window.CompletionList.IsFiltering = false;
        window.StartOffset = StartOf(items, caret);
        foreach (var item in items) window.CompletionList.CompletionData.Add(new SqlCompletionData(item) { AcceptAt = AcceptCompletionAtCursors });
        window.CompletionList.SelectionChanged += (_, _) => ShowDetail(window);
        window.CompletionList.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) =>
        {
            if (_completionHasMore && window.CompletionList.ScrollViewer is { } scroll && AtBottom(scroll))
                Dispatcher.UIThread.Post(() => LoadMoreCompletion(window), DispatcherPriority.Background);
        });
        window.Closed += (_, _) =>
        {
            document.Changing -= CloseOnForeignChange;
            document.Changed -= RefreshOnChange;
            HideDetail();
            if (ReferenceEquals(_completion, window)) _completion = null;
        };
        _completion = window;
        window.Show();
        // The keys scroll the list themselves (SelectIndex) and so does a refresh; the list box's own scroll to the selection would
        // jump back to the top each time a page is appended under a selection near the top. Set once shown: the template is applied.
        window.CompletionList.ListBox.AutoScrollToSelectedItem = false;
        window.CompletionList.SelectedItem = window.CompletionList.CompletionData[0];   // the best match: Enter takes it
    }

    // Where the list's range starts: after an opening quote (the list narrows on what follows it; the quote is replaced too),
    // but on the whole "*" or "o.*" of an expansion.
    private int StartOf(IReadOnlyList<CompletionItem> items, int caret)
    {
        var start = items[0].ReplaceStart;
        if (start < caret && items[0].Kind != CompletionKind.Expansion && Editor.Document.GetCharAt(start) is '"' or '[' or '`') start++;
        return start;
    }

    private CompletionItem? _movedTo;

    /// <summary>
    /// Replaces the items of the open list by a fresh <see cref="SqlCompletion"/> answer for the text typed so far. The selection
    /// stays on the item the user moved to when it is still offered, else it goes to the best match. Nothing left: the list closes.
    /// </summary>
    private void RefreshCompletion(CompletionWindow window)
    {
        if (!ReferenceEquals(_completion, window) || _vm is not { } vm) return;
        var caret = Editor.CaretOffset;
        if (caret < window.StartOffset) return;   // AvaloniaEdit closes it
        // A new word starts again from one page.
        var limit = CompletionPageSize;
        var items = SqlCompletion.Complete(Editor.Text, caret, vm.CompletionSchema, vm.Connection.Kind, limit, snippets: true);
        if (items.Count == 0 || StartOf(items, caret) != window.StartOffset)
        {
            window.Close();
            return;
        }
        _completionLimit = limit;
        _completionHasMore = items.Count >= limit;

        var list = window.CompletionList;
        var data = list.CompletionData;
        var kept = _movedTo;
        _movedTo = null;
        // CompletionData is a plain List: the list box is never told it changed. It kept showing the rows of the first prefix while
        // Down walked the new items (two left: it flipped between the first two rows), and its selection kept stale indexes (it threw).
        // Detached while refilled, then attached again: it rebuilds its rows and its selection from the new items.
        var box = list.ListBox;
        box.ItemsSource = null;
        data.Clear();
        SqlCompletionData? select = null;
        foreach (var item in items)
        {
            var d = new SqlCompletionData(item) { AcceptAt = AcceptCompletionAtCursors };
            if (kept is not null && select is null && item.Kind == kept.Kind && item.Text == kept.Text) select = d;
            data.Add(d);
        }
        box.ItemsSource = data;
        list.SelectedItem = select ?? data[0];
        list.ScrollIntoView(list.SelectedItem);
    }

    // ---- paging: one page at first, the next one at the bottom of the list ----

    private int _completionLimit;
    private bool _completionHasMore;

    private static int CompletionPageSize => SettingsService.Instance.Current.Editor.CompletionPageSize;

    // Only a list that scrolls: a page that fits whole would otherwise load every page at once.
    private static bool AtBottom(ScrollViewer scroll) =>
        scroll.Extent.Height > scroll.Viewport.Height && scroll.Offset.Y + scroll.Viewport.Height >= scroll.Extent.Height - 1;

    private void OnCompletionKeyDown(object? sender, KeyEventArgs e)
    {
        if (_completion is not { } window || !_completionHasMore || e.KeyModifiers != KeyModifiers.None) return;
        var box = window.CompletionList.ListBox;
        var last = box.ItemCount - 1;
        if ((e.Key == Key.Down && box.SelectedIndex >= last) || (e.Key == Key.PageDown && box.SelectedIndex + box.VisibleItemCount >= last))
            LoadMoreCompletion(window);
    }

    /// <summary>
    /// Appends the next page of items for the same text: the ranking is a pure function of the text, so the larger answer starts
    /// with the items already shown. The selection and the scroll position stay where they are.
    /// </summary>
    private void LoadMoreCompletion(CompletionWindow window)
    {
        if (!ReferenceEquals(_completion, window) || !_completionHasMore || _vm is not { } vm) return;
        var caret = Editor.CaretOffset;
        var limit = _completionLimit + CompletionPageSize;
        var items = SqlCompletion.Complete(Editor.Text, caret, vm.CompletionSchema, vm.Connection.Kind, limit, snippets: true);
        if (items.Count == 0 || StartOf(items, caret) != window.StartOffset) return;   // the text moved on: the refresh rebuilds the list
        _completionLimit = limit;
        _completionHasMore = items.Count >= limit;

        var list = window.CompletionList;
        var data = list.CompletionData;
        if (items.Count <= data.Count) return;
        var selected = list.SelectedItem;
        var offset = list.ScrollViewer?.Offset;
        // Detached while it grows, as in RefreshCompletion: a plain List never tells the list box.
        var box = list.ListBox;
        box.ItemsSource = null;
        foreach (var item in items.Skip(data.Count)) data.Add(new SqlCompletionData(item) { AcceptAt = AcceptCompletionAtCursors });
        box.ItemsSource = data;
        list.SelectedItem = selected;
        if (offset is not { } at || list.ScrollViewer is not { } scroll) return;
        // Laid out first, so the offset is not clamped to the extent of a list box that has no rows yet.
        box.UpdateLayout();
        scroll.Offset = at;
    }

    // ---- detail pane: a popup of this view, right of the list and top-aligned with it ----

    private Popup? _detail;

    /// <summary>The detail pane while it shows the selected item's description; null otherwise.</summary>
    internal Popup? OpenDetail => _detail is { IsOpen: true } ? _detail : null;

    private void ShowDetail(CompletionWindow window)
    {
        if (window.CompletionList.SelectedItem is not SqlCompletionData { DetailPane: { } pane })
        {
            HideDetail();
            return;
        }
        if (_detail is null)
        {
            _detail = new Popup
            {
                Placement = PlacementMode.AnchorAndGravity,
                PlacementAnchor = PopupAnchor.TopLeft,
                PlacementGravity = PopupGravity.BottomRight,
                PlacementTarget = this,
                IsLightDismissEnabled = false,
                Focusable = false,
            };
            LogicalChildren.Add(_detail);
        }
        _detail.Child = pane;
        // The list is a popup of its own: placed after it is laid out, from its screen position (a placement target in another
        // top level is not resolved by the positioner).
        Dispatcher.UIThread.Post(() => PlaceDetail(window), DispatcherPriority.Background);
    }

    private void PlaceDetail(CompletionWindow window)
    {
        if (_detail is null || !ReferenceEquals(_completion, window) || _detail.Child is null) return;
        var list = window.CompletionList;
        if (TopLevel.GetTopLevel(list) is not { } host || list.Bounds.Width <= 0) return;
        var origin = this.PointToClient(host.PointToScreen(list.TranslatePoint(new Point(), host) ?? new Point()));
        _detail.PlacementRect = new Rect(origin.X + list.Bounds.Width + 6, origin.Y, 1, 1);
        _detail.IsOpen = false;   // a popup takes a new placement when it opens
        _detail.IsOpen = true;
    }

    private void HideDetail()
    {
        if (_detail is null) return;
        _detail.IsOpen = false;
        _detail.Child = null;
    }
}
