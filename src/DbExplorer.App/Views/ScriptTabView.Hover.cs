using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

// Hover card and go to definition in the editor. Resting the pointer on a name shows what it is (SqlHoverCard), and the error
// of a failed statement when the pointer is on its underline (the only place that message shows: no second tooltip).
// Ctrl held over a name that can be gone to underlines it; Ctrl+click, F12 and the menu item go there through the view-model.
public partial class ScriptTabView
{
    private static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(400);
    private static Application? s_hoverStyledApp;

    private readonly LinkUnderlineRenderer _link = new();
    private DispatcherTimer? _hoverTimer;
    private Popup? _hover;
    private Point? _pointer;              // last pointer position over the text view, in its coordinates
    private Rect _hoverBounds;            // where the shown card's name is: moving out of it hides the card
    private Cursor? _cursorBeforeLink;
    private bool _linkCursor;
    private int? _menuPointerOffset;     // where the right-click was, for the menu's "Go to definition"
    private int _menuDefinitionOffset;

    /// <summary>The hover card while it shows; null otherwise.</summary>
    internal Control? OpenHoverCard => _hover is { IsOpen: true } ? _hover.Child : null;

    /// <summary>The range the Ctrl+hover underline marks; null when nothing is underlined.</summary>
    internal (int Start, int Length)? LinkRange => _link.Range;

    // Its look is added to the application on first use, like the completion's (the card shares the completion's detail style).
    private static void EnsureHoverStyles()
    {
        EnsureCompletionStyles();
        if (Application.Current is not { } app || ReferenceEquals(s_hoverStyledApp, app)) return;
        s_hoverStyledApp = app;
        app.Styles.Add(new StyleInclude(new Uri("avares://DbExplorer/")) { Source = new Uri("avares://DbExplorer/Views/SqlHoverStyles.axaml") });
    }

    private void InitHover()
    {
        var view = Editor.TextArea.TextView;
        view.BackgroundRenderers.Add(_link);
        view.PointerMoved += OnHoverPointerMoved;
        view.PointerExited += (_, _) =>
        {
            _pointer = null;
            _hoverTimer?.Stop();
            HideHover();
            ClearLink();
        };
        view.ScrollOffsetChanged += (_, _) =>
        {
            HideHover();
            ClearLink();
        };
        Editor.TextChanged += (_, _) =>
        {
            HideHover();
            ClearLink();
        };
        Editor.TextArea.AddHandler(PointerPressedEvent, OnLinkPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnHoverKeyDown, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, OnHoverKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        ActualThemeVariantChanged += (_, _) => ApplyLinkBrush();
        AttachedToVisualTree += (_, _) => ApplyLinkBrush();
        DetachedFromVisualTree += (_, _) =>
        {
            _hoverTimer?.Stop();
            HideHover();
            ClearLink();
        };
    }

    private void ApplyLinkBrush()
    {
        _link.Brush = this.TryFindResource("DbxLink", ActualThemeVariant, out var value) ? value as IBrush : null;
        Editor.TextArea.TextView.InvalidateLayer(_link.Layer);
    }

    // ---- what is under a point ----

    /// <summary>The name under <paramref name="at"/> (text view coordinates), only when the point is on its letters.</summary>
    private SqlSymbol? SymbolAtPoint(Point at)
    {
        if (_vm is not { } vm || at.X < 0 || OffsetAt(at) is not { } offset) return null;
        return vm.SymbolAt(offset) is { } symbol && SegmentBounds(symbol.Start, symbol.Length) is { } bounds && bounds.Contains(at)
            ? symbol
            : null;
    }

    /// <summary>The box around a range of the visible text (text view coordinates); null when it is not on screen.</summary>
    private Rect? SegmentBounds(int start, int length)
    {
        var view = Editor.TextArea.TextView;
        if (!view.VisualLinesValid || length <= 0 || start + length > Editor.Document.TextLength) return null;
        Rect? box = null;
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(view, new TextSegment { StartOffset = start, Length = length }))
            box = box is { } b ? b.Union(rect) : rect;
        return box?.Inflate(new Thickness(0, 0, 0, 2));
    }

    // ---- the card ----

    private void OnHoverPointerMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(Editor.TextArea.TextView);
        if (_pointer == at) return;
        _pointer = at;
        UpdateLink(e.KeyModifiers == KeyModifiers.Control);
        if (OpenHoverCard is not null && !_hoverBounds.Contains(at)) HideHover();
        if (OpenHoverCard is not null) return;   // still on the same name: the card stays
        _hoverTimer ??= NewHoverTimer();
        _hoverTimer.Stop();
        _hoverTimer.Start();
    }

    private DispatcherTimer NewHoverTimer()
    {
        var timer = new DispatcherTimer { Interval = HoverDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_pointer is { } at && _completion is null) ShowHoverAtPoint(at);   // the completion list has the stage
        };
        return timer;
    }

    private bool ShowHoverAtPoint(Point at)
    {
        var view = Editor.TextArea.TextView;
        var symbol = SymbolAtPoint(at);
        var error = _squiggle.Message is { } message && _squiggle.HitTest(view, at) ? message : null;
        var bounds = symbol is not null ? SegmentBounds(symbol.Start, symbol.Length) : null;
        if (error is not null && bounds is null) bounds = new Rect(at.X - 4, at.Y - 8, 8, 16);
        if (bounds is not { } anchor || SqlHoverCardFor(symbol, error) is not { } card) return false;
        ShowHover(card, anchor);
        return true;
    }

    private static Control? SqlHoverCardFor(SqlSymbol? symbol, string? error)
    {
        EnsureHoverStyles();
        var card = SqlHoverCard.Build(symbol, error);
        if (card is not null) card.IsHitTestVisible = false;   // the pointer goes on to the editor under it
        return card;
    }

    private void ShowHover(Control card, Rect anchor)
    {
        if (_hover is null)
        {
            _hover = new Popup
            {
                Placement = PlacementMode.AnchorAndGravity,
                PlacementAnchor = PopupAnchor.BottomLeft,
                PlacementGravity = PopupGravity.BottomRight,
                PlacementTarget = Editor.TextArea.TextView,
                IsLightDismissEnabled = false,
                Focusable = false,
                IsHitTestVisible = false,
            };
            LogicalChildren.Add(_hover);
        }
        _hoverBounds = anchor;
        _hover.Child = card;
        _hover.PlacementRect = anchor.WithY(anchor.Y + 2);
        _hover.IsOpen = false;   // a popup takes a new placement when it opens
        _hover.IsOpen = true;
    }

    private void HideHover()
    {
        if (_hover is not { IsOpen: true }) return;
        _hover.IsOpen = false;
        _hover.Child = null;
    }

    /// <summary>For tests and screenshots: the card of the name (or error) at <paramref name="offset"/>, as a pause there shows it.</summary>
    internal bool ShowHoverAt(int offset)
    {
        _pointer = PointAt(offset);
        return ShowHoverAtPoint(_pointer.Value);
    }

    // Inside the letter after the offset, as a pointer resting on it (text view coordinates).
    private Point PointAt(int offset)
    {
        var view = Editor.TextArea.TextView;
        view.EnsureVisualLines();
        var location = Editor.Document.GetLocation(Math.Clamp(offset, 0, Editor.Document.TextLength));
        return view.GetVisualPosition(new TextViewPosition(location), VisualYPosition.LineMiddle) - view.ScrollOffset + new Point(1, 0);
    }

    // ---- Ctrl: underline, hand cursor, click ----

    private void OnHoverKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl)
        {
            UpdateLink(e.KeyModifiers == KeyModifiers.Control);
            return;
        }
        if (!ScriptTabKeys.IsModifier(e.Key))
        {
            _hoverTimer?.Stop();
            HideHover();
            ClearLink();
        }
    }

    private void OnHoverKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl) ClearLink();
    }

    private void UpdateLink(bool ctrl)
    {
        if (ctrl && _pointer is { } at && _vm is { } vm && SymbolAtPoint(at) is { } symbol && vm.GoToDefinitionDisabledReason(symbol.Start) is null)
            ShowLink(symbol.Start, symbol.Length);
        else ClearLink();
    }

    /// <summary>For tests: Ctrl held with the pointer on <paramref name="offset"/>.</summary>
    internal void CtrlHoverAt(int offset)
    {
        _pointer = PointAt(offset);
        UpdateLink(ctrl: true);
    }

    private void ShowLink(int start, int length)
    {
        var view = Editor.TextArea.TextView;
        _link.Set(view, start, length);
        if (_linkCursor) return;
        _cursorBeforeLink = view.Cursor;
        view.Cursor = new Cursor(StandardCursorType.Hand);
        _linkCursor = true;
    }

    private void ClearLink()
    {
        _link.Clear();
        if (!_linkCursor) return;
        Editor.TextArea.TextView.Cursor = _cursorBeforeLink;
        _linkCursor = false;
    }

    private void OnLinkPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _hoverTimer?.Stop();
        HideHover();
        var view = Editor.TextArea.TextView;
        var at = e.GetPosition(view);
        var point = e.GetCurrentPoint(view).Properties;
        if (point.IsRightButtonPressed)
        {
            _menuPointerOffset = at.X >= 0 ? OffsetAt(at) : null;
            return;
        }
        if (e.KeyModifiers != KeyModifiers.Control || e.ClickCount != 1 || !point.IsLeftButtonPressed) return;
        if (_vm is not { } vm || SymbolAtPoint(at) is not { } symbol || vm.GoToDefinitionDisabledReason(symbol.Start) is not null) return;
        e.Handled = true;   // not AvaloniaEdit's Ctrl+click (a word selection)
        ClearLink();
        GoToDefinition(vm, symbol.Start, preferData: true);
    }

    private static void GoToDefinition(ScriptTabViewModel vm, int offset, bool preferData = false) =>
        _ = RunSafe(vm, () => vm.GoToDefinitionAsync(offset, preferData));

    // ---- the menu item ----

    private void UpdateGoToDefinitionItem()
    {
        _menuDefinitionOffset = _menuPointerOffset ?? Editor.CaretOffset;
        _menuPointerOffset = null;
        var reason = _vm is { } vm ? vm.GoToDefinitionDisabledReason(_menuDefinitionOffset) : "No script is open.";
        MenuGoToDefinition.IsEnabled = reason is null;
        ToolTip.SetTip(MenuGoToDefinition, reason);
    }

    private void OnMenuGoToDefinition(object? sender, RoutedEventArgs e)
    {
        if (_vm is { } vm) GoToDefinition(vm, _menuDefinitionOffset);
    }
}
