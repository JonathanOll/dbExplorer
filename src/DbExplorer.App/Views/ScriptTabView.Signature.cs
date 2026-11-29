using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// Signature help: while the caret is in the arguments of a known function, a small card above the caret shows its signature
/// with the current argument stressed (accent, semibold) (<see cref="SqlSignatureHelp"/>, built-ins and the user's routines already loaded). It opens
/// on '(' (typed, or inserted by the completion), follows ',' and the caret, closes on the closing ')', on Esc and when the
/// caret leaves the call.
/// </summary>
public partial class ScriptTabView
{
    private Popup? _signature;
    private SignatureHint? _signatureHint;

    /// <summary>The signature card while it shows; null otherwise.</summary>
    internal Popup? OpenSignature => _signature is { IsOpen: true } ? _signature : null;

    /// <summary>What the open card shows (tests); null when closed.</summary>
    internal SignatureHint? SignatureShown => OpenSignature is null ? null : _signatureHint;

    private void InitSignatureHelp()
    {
        Editor.Document.Changed += OnSignatureDocumentChanged;   // the view keeps its document
        Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (_signature is { IsOpen: true }) Dispatcher.UIThread.Post(UpdateSignature, DispatcherPriority.Background);
        };
        Editor.TextArea.AddHandler(KeyDownEvent, (_, e) =>
        {
            // The completion list takes Esc first; the next Esc closes the card.
            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && _signature is { IsOpen: true } && _completion is null)
            {
                CloseSignature();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Editor.TextArea.LostFocus += (_, _) => CloseSignature();
        Editor.TextArea.TextView.ScrollOffsetChanged += (_, _) =>
        {
            if (_signature is { IsOpen: true }) Dispatcher.UIThread.Post(UpdateSignature, DispatcherPriority.Background);
        };
        DetachedFromVisualTree += (_, _) => CloseSignature();
    }

    // An opening parenthesis or a comma just typed (or a completion that ends with one) asks; an open card follows every change.
    private void OnSignatureDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_signature is { IsOpen: true } || OpensSignature(e.InsertedText.Text))
            Dispatcher.UIThread.Post(UpdateSignature, DispatcherPriority.Background);
    }

    private static bool OpensSignature(string inserted) =>
        inserted.Length is > 0 and < 200 && (inserted[^1] == '(' || inserted == "," || inserted.EndsWith("()", StringComparison.Ordinal));

    /// <summary>Shows, moves or closes the card for the caret's current place.</summary>
    internal void UpdateSignature()
    {
        if (_vm is not { } vm || _multi is not null || Editor.SelectionLength > 0 || !Editor.TextArea.IsKeyboardFocusWithin)
        {
            CloseSignature();
            return;
        }
        var caret = Editor.CaretOffset;
        if (SqlSignatureHelp.At(Editor.Text, caret, vm.CompletionSchema, vm.Connection.Kind) is not { } hint)
        {
            CloseSignature();
            return;
        }
        EnsureCompletionStyles();
        if (_signature is null)
        {
            _signature = new Popup
            {
                Placement = PlacementMode.AnchorAndGravity,
                PlacementAnchor = PopupAnchor.TopLeft,
                PlacementGravity = PopupGravity.BottomRight,   // the rect is the card's top-left corner
                PlacementTarget = this,
                IsLightDismissEnabled = false,
                Focusable = false,
            };
            LogicalChildren.Add(_signature);
        }
        if (!Same(_signatureHint, hint)) _signature.Child = BuildSignatureCard(hint);
        _signatureHint = hint;

        // Above the caret's line when the card fits in the visible text, else below it (SignaturePlacement).
        var view = Editor.TextArea.TextView;
        var location = new TextViewPosition(Editor.Document.GetLocation(caret));
        var top = view.GetVisualPosition(location, VisualYPosition.LineTop) - view.ScrollOffset;
        var bottom = view.GetVisualPosition(location, VisualYPosition.LineBottom) - view.ScrollOffset;
        if (view.TranslatePoint(top, this) is not { } at || view.TranslatePoint(bottom, this) is not { } below
            || view.TranslatePoint(default, this) is not { } origin) return;
        var card = _signature.Child!;
        card.Measure(Size.Infinity);   // the popup's child is in the logical tree: its styles apply before it opens
        var corner = SignaturePlacement.Place(at.X, at.Y, below.Y, card.DesiredSize, new Rect(origin, view.Bounds.Size));
        var rect = new Rect(corner, new Size(1, 1));
        if (_signature.IsOpen && _signature.PlacementRect == rect) return;
        _signature.PlacementRect = rect;
        _signature.IsOpen = false;   // a popup takes a new placement when it opens
        _signature.IsOpen = true;
    }

    // The record compares its parameter list by reference: a new hint for the same card must not rebuild it on every keystroke.
    private static bool Same(SignatureHint? a, SignatureHint b) =>
        a is not null && a.Head == b.Head && a.Tail == b.Tail && a.Current == b.Current && a.Summary == b.Summary
        && a.Parameters.SequenceEqual(b.Parameters);

    private void CloseSignature()
    {
        if (_signature is null) return;
        _signature.IsOpen = false;
        _signatureHint = null;
    }

    /// <summary>The card: the signature in the code font with the current parameter stressed, the summary dim under it.</summary>
    internal static Control BuildSignatureCard(SignatureHint hint)
    {
        var line = new TextBlock();
        line.Classes.Add("sigLine");
        line.Inlines!.Add(new Run(hint.Head));
        for (var i = 0; i < hint.Parameters.Count; i++)
        {
            if (i > 0) line.Inlines.Add(new Run(", "));
            // A variadic call past the last parameter stresses the last one ("value, …").
            var current = i == Math.Min(hint.Current, hint.Parameters.Count - 1);
            var run = new Run(hint.Parameters[i]);
            if (current)
            {
                // Accent and semibold: the full text colour alone is too close to the dim one in the light theme.
                run.FontWeight = FontWeight.SemiBold;
                run.Bind(TextElement.ForegroundProperty, line.GetResourceObservable("DbxAccent"));
            }
            line.Inlines.Add(run);
        }
        line.Inlines.Add(new Run(hint.Tail));
        var panel = new StackPanel();
        panel.Classes.Add("cmpDoc");
        panel.Children.Add(line);
        if (hint.Summary is { Length: > 0 } summary)
        {
            var body = new TextBlock { Text = summary };
            body.Classes.Add("cmpDocBody");
            panel.Children.Add(body);
        }
        var card = new Border { Child = panel };
        card.Classes.Add("cmpDocCard");
        card.Classes.Add("sigCard");
        return card;
    }
}
