using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Views;

/// <summary>The key press read by a <see cref="ShortcutCaptureBox"/>.</summary>
public sealed class ShortcutCapturedEventArgs(RoutedEvent routedEvent, Gesture gesture) : RoutedEventArgs(routedEvent)
{
    public Gesture Gesture { get; } = gesture;
}

/// <summary>
/// The key cap of the Settings > Shortcuts page that reads a new shortcut. A click (or Enter / Space) starts the capture and the
/// cap says "Press keys..."; modifier keys alone wait; the first real key raises <see cref="Captured"/>, runs
/// <see cref="Command"/> with the gesture and ends the capture. Escape or losing the focus cancels. While capturing every key
/// is handled, so no shortcut of the window runs (the Settings dialog also leaves its own keys alone, see
/// <see cref="SettingsDialog"/>); out of capture Tab and Shift+Tab move the focus as anywhere else.
/// </summary>
public sealed class ShortcutCaptureBox : Control
{
    public const string PromptText = "Press keys...";

    public static readonly StyledProperty<bool> IsCapturingProperty =
        AvaloniaProperty.Register<ShortcutCaptureBox, bool>(nameof(IsCapturing), defaultBindingMode: BindingMode.TwoWay);

    /// <summary>Run to start a capture (the row's <c>BeginCaptureCommand</c>, which ends the capture of the other rows); without it the box sets <see cref="IsCapturing"/> itself.</summary>
    public static readonly StyledProperty<ICommand?> StartCommandProperty =
        AvaloniaProperty.Register<ShortcutCaptureBox, ICommand?>(nameof(StartCommand));

    /// <summary>Run with the captured <see cref="Gesture"/>, after the capture has ended.</summary>
    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<ShortcutCaptureBox, ICommand?>(nameof(Command));

    public static readonly RoutedEvent<ShortcutCapturedEventArgs> CapturedEvent =
        RoutedEvent.Register<ShortcutCaptureBox, ShortcutCapturedEventArgs>(nameof(Captured), RoutingStrategies.Bubble);

    private readonly Border _cap;
    private readonly PathIcon _add;
    private readonly TextBlock _prompt;

    static ShortcutCaptureBox()
    {
        FocusableProperty.OverrideDefaultValue<ShortcutCaptureBox>(true);
        CursorProperty.OverrideDefaultValue<ShortcutCaptureBox>(new Cursor(StandardCursorType.Hand));
    }

    public ShortcutCaptureBox()
    {
        _add = new PathIcon { Width = 10, Height = 10, Classes = { "add" } };
        _add.Bind(PathIcon.DataProperty, this.GetResourceObservable("IconAdd"));
        _prompt = new TextBlock { Text = PromptText, IsVisible = false };
        _cap = new Border
        {
            Classes = { "kbd", "keycap" },
            Child = new Panel { Children = { _add, _prompt } },
        };
        VisualChildren.Add(_cap);
        LogicalChildren.Add(_cap);
    }

    public bool IsCapturing
    {
        get => GetValue(IsCapturingProperty);
        set => SetValue(IsCapturingProperty, value);
    }

    public ICommand? StartCommand
    {
        get => GetValue(StartCommandProperty);
        set => SetValue(StartCommandProperty, value);
    }

    public ICommand? Command
    {
        get => GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public event EventHandler<ShortcutCapturedEventArgs>? Captured
    {
        add => AddHandler(CapturedEvent, value);
        remove => RemoveHandler(CapturedEvent, value);
    }

    /// <summary>What the cap says: the prompt while capturing, empty when it only shows its "+" icon.</summary>
    public string ShownText => IsCapturing ? PromptText : "";

    /// <summary>Starts a capture and takes the focus.</summary>
    public void BeginCapture()
    {
        if (!IsFocused) Focus(NavigationMethod.Pointer);
        if (StartCommand is { } start)
        {
            if (start.CanExecute(null)) start.Execute(null);
        }
        else IsCapturing = true;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != IsCapturingProperty) return;

        var capturing = change.GetNewValue<bool>();
        _cap.Classes.Set("capturing", capturing);
        _add.IsVisible = !capturing;
        _prompt.IsVisible = capturing;
        // Capture started from the view model (another control ran the row's command): the keys must come here.
        if (capturing && !IsFocused) Focus();
        WatchClicks(capturing);
    }

    // A click on text or empty space moves no focus, so losing the focus is not enough: any press outside the box ends the
    // capture, or the next key typed anywhere would be recorded.
    private TopLevel? _watched;

    private void WatchClicks(bool on)
    {
        _watched?.RemoveHandler(PointerPressedEvent, OnAnyPointerPressed);
        _watched = on ? TopLevel.GetTopLevel(this) : null;
        _watched?.AddHandler(PointerPressedEvent, OnAnyPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnAnyPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && (ReferenceEquals(source, this) || this.IsVisualAncestorOf(source))) return;
        IsCapturing = false;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        WatchClicks(false);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        Focus(NavigationMethod.Pointer);
        if (!IsCapturing) BeginCapture();
    }

    protected override void OnLostFocus(RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        IsCapturing = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsCapturing)
        {
            // Out of capture the box is a button: Enter or Space opens it, Tab and everything else go on as usual.
            if (e is { Key: Key.Enter or Key.Space, KeyModifiers: KeyModifiers.None })
            {
                e.Handled = true;
                BeginCapture();
            }
            base.OnKeyDown(e);
            return;
        }

        // Capturing: nothing goes further, not even Tab, so no shortcut of the window runs on the key being recorded.
        e.Handled = true;
        if (e is { Key: Key.Escape, KeyModifiers: KeyModifiers.None })
        {
            IsCapturing = false;
            return;
        }
        if (IsWaitKey(e.Key)) return;

        var gesture = GestureKeys.From(e.Key, e.KeyModifiers);
        IsCapturing = false;
        RaiseEvent(new ShortcutCapturedEventArgs(CapturedEvent, gesture));
        if (Command is { } command && command.CanExecute(gesture)) command.Execute(gesture);
    }

    // Modifiers alone wait for the key they go with; IME and dead keys (^ on AZERTY) are not a key of their own.
    private static bool IsWaitKey(Key key) => key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.ImeProcessed or Key.DeadCharProcessed or Key.System;

    // A bare Control gets a peer that says nothing useful: without this the box is not announced as a button, and the name
    // set in AutomationProperties.Name never reaches a screen reader.
    protected override AutomationPeer OnCreateAutomationPeer() => new CaptureBoxPeer(this);

    private sealed class CaptureBoxPeer(ShortcutCaptureBox owner) : ControlAutomationPeer(owner), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

        // While it records, the box says what it waits for (its cap shows the same text).
        protected override string? GetHelpTextCore() => owner.IsCapturing ? PromptText : base.GetHelpTextCore();

        public void Invoke()
        {
            if (!owner.IsCapturing) owner.BeginCapture();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _cap.Measure(availableSize);
        return _cap.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _cap.Arrange(new Rect(finalSize));
        return finalSize;
    }
}
