using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.Settings;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Tests;

/// <summary>
/// Shortcut labels per keyboard layout (with the characters user32 gives each virtual key on US QWERTY and French AZERTY,
/// so no real keyboard is needed) and the layout-free alternatives of the keys that move between layouts.
/// </summary>
public class KeyLabelsTests
{
    // MapVirtualKeyEx(vk, MAPVK_VK_TO_CHAR) of the two layouts (read on Windows 10; '^' is a dead key of AZERTY).
    private static readonly Dictionary<int, char> Us = new()
    {
        [0xBF] = '/', [0xDB] = '[', [0xDD] = ']', [0xBB] = '=', [0xBD] = '-', [0xBC] = ',', [0xBE] = '.', [0xBA] = ';',
        [0xDE] = '\'', [0xC0] = '`', [0xDC] = '\\', [0x31] = '1', [0x30] = '0',
    };

    private static readonly Dictionary<int, char> Azerty = new()
    {
        [0xBF] = ':', [0xDB] = ')', [0xDD] = '^', [0xBB] = '=', [0xBC] = ',', [0xBE] = ';', [0xBA] = '$',
        [0xDE] = '²', [0xC0] = 'ù', [0xDC] = '*', [0x31] = '&', [0x30] = 'à',
    };

    private static KeyLabels Layout(Dictionary<int, char> map) => new(vk => map.TryGetValue(vk, out var c) ? c : '\0');

    [Theory]
    [InlineData("Ctrl+/", "Ctrl+/", "Ctrl+:")]
    [InlineData("Ctrl+Shift+[ / ]", "Ctrl+Shift+[ / ]", "Ctrl+Shift+) / ^")]
    [InlineData("Ctrl+= / Ctrl+-", "Ctrl+= / Ctrl+-", "Ctrl+= / Ctrl+Num -")]
    [InlineData("Ctrl++ / Ctrl+-", "Ctrl++ / Ctrl+-", "Ctrl++ / Ctrl+Num -")]
    [InlineData("Ctrl+,", "Ctrl+,", "Ctrl+,")]
    [InlineData("Ctrl+K, Ctrl+0", "Ctrl+K, Ctrl+0", "Ctrl+K, Ctrl+0")]   // the comma of a chord is no key; digits stay digits
    [InlineData("Ctrl+1 to 9", "Ctrl+1 to 9", "Ctrl+1 to 9")]
    [InlineData("Fold (Ctrl+Shift+[)", "Fold (Ctrl+Shift+[)", "Fold (Ctrl+Shift+))")]
    [InlineData("Ctrl+Shift+Num - / Num +", "Ctrl+Shift+Num - / Num +", "Ctrl+Shift+Num - / Num +")]
    [InlineData("Alt+Up / Down", "Alt+Up / Down", "Alt+Up / Down")]
    public void Localize_GivesTheCharacterOfTheSameKey(string us, string onUs, string onAzerty)
    {
        Assert.Equal(onUs, Layout(Us).Localize(us));
        Assert.Equal(onAzerty, Layout(Azerty).Localize(us));
    }

    [Theory]
    [InlineData(Key.OemQuestion, KeyModifiers.Control, "Ctrl+/", "Ctrl+:")]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+[", "Ctrl+Shift+)")]
    [InlineData(Key.OemPlus, KeyModifiers.Control, "Ctrl+=", "Ctrl+=")]
    [InlineData(Key.OemComma, KeyModifiers.Control, "Ctrl+,", "Ctrl+,")]
    [InlineData(Key.D1, KeyModifiers.Control, "Ctrl+1", "Ctrl+1")]
    [InlineData(Key.D0, KeyModifiers.Control, "Ctrl+0", "Ctrl+0")]
    [InlineData(Key.Enter, KeyModifiers.Control, "Ctrl+Enter", "Ctrl+Enter")]
    [InlineData(Key.Subtract, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+Num -", "Ctrl+Shift+Num -")]
    [InlineData(Key.A, KeyModifiers.Shift | KeyModifiers.Alt, "Shift+Alt+A", "Shift+Alt+A")]
    [InlineData(Key.Pause, KeyModifiers.Control, "Ctrl+Break", "Ctrl+Break")]
    [InlineData(Key.Cancel, KeyModifiers.Control, "Ctrl+Break", "Ctrl+Break")]   // Ctrl+Break reaches the app as Cancel
    public void AGesture_IsShownWithTheKeyCaps(Key key, KeyModifiers modifiers, string onUs, string onAzerty)
    {
        var us = KeyLabels.UsText(new KeyGesture(key, modifiers));
        Assert.Equal(onUs, Layout(Us).Localize(us));
        Assert.Equal(onAzerty, Layout(Azerty).Localize(us));
    }

    [Fact]
    public void TheCurrentLayout_AlwaysGivesALabel()
    {
        Assert.False(string.IsNullOrEmpty(KeyLabels.Show("Ctrl+/")));
        Assert.Equal("Ctrl+K, Ctrl+C", KeyLabels.Show("Ctrl+K, Ctrl+C"));   // letters never change
    }

    [Fact]
    public void Digits_WorkWithOrWithoutShift_AndOnTheNumpad()
    {
        // AZERTY prints "&" on the 1 key and needs Shift for the digit: both ways open the result tab.
        Assert.Equal(0, ScriptTabKeys.ResultTabIndex(Key.D1, KeyModifiers.Control));
        Assert.Equal(0, ScriptTabKeys.ResultTabIndex(Key.D1, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(8, ScriptTabKeys.ResultTabIndex(Key.NumPad9, KeyModifiers.Control));
        Assert.Null(ScriptTabKeys.ResultTabIndex(Key.D0, KeyModifiers.Control));
        Assert.Null(ScriptTabKeys.ResultTabIndex(Key.D1, KeyModifiers.Alt));
        Assert.Equal(2, ScriptTabKeys.DigitOf(Key.D2, KeyModifiers.Alt | KeyModifiers.Shift, KeyModifiers.Alt));
        Assert.Null(ScriptTabKeys.DigitOf(Key.NumPad2, KeyModifiers.Alt, KeyModifiers.Alt));   // Alt+numpad types a character code

        Assert.Equal(ScriptKeyAction.ZoomReset, ScriptTabKeys.Resolve(Key.D0, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ScriptKeyAction.ZoomReset, ScriptTabKeys.Resolve(Key.NumPad0, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.FoldAll, ScriptTabKeys.ResolveChord(Key.D0, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ScriptKeyAction.FoldAll, ScriptTabKeys.ResolveChord(Key.NumPad0, KeyModifiers.Control));
    }

    [Fact]
    public void ZoomKeys_TakeTheNumpad_AndShiftWithTheZero()
    {
        Assert.Equal(ZoomKey.In, ZoomKeys.Resolve(Key.OemPlus, KeyModifiers.Control));
        Assert.Equal(ZoomKey.In, ZoomKeys.Resolve(Key.OemPlus, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ZoomKey.In, ZoomKeys.Resolve(Key.Add, KeyModifiers.Control));
        Assert.Equal(ZoomKey.Out, ZoomKeys.Resolve(Key.Subtract, KeyModifiers.Control));
        Assert.Equal(ZoomKey.Reset, ZoomKeys.Resolve(Key.D0, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ZoomKey.None, ZoomKeys.Resolve(Key.Add, KeyModifiers.Control | KeyModifiers.Shift));   // that one unfolds
    }

    [Fact]
    public void TheFoldKeys_HaveLayoutFreeForms()
    {
        Assert.Equal(ScriptKeyAction.Fold, ScriptTabKeys.Resolve(Key.Subtract, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ScriptKeyAction.Unfold, ScriptTabKeys.Resolve(Key.Add, KeyModifiers.Control | KeyModifiers.Shift));
        Assert.Equal(ScriptKeyAction.ToggleFold, ScriptTabKeys.ResolveChord(Key.L, KeyModifiers.Control));
        Assert.Equal(ScriptKeyAction.ZoomIn, ScriptTabKeys.Resolve(Key.Add, KeyModifiers.Control));   // without Shift: zoom, as before
    }

    [Fact]
    public void FoldMarginTip_ReadsTheFoldBindings()
    {
        var bindings = new KeyBindingService(new SettingsService(new AppSettings()));

        Assert.Equal(KeyLabels.Show("Fold (Ctrl+Shift+[ or Ctrl+Shift+Num -)"), FoldMargin.TipFor(folded: false, bindings));
        Assert.Equal(KeyLabels.Show("Unfold (Ctrl+Shift+] or Ctrl+Shift+Num +)"), FoldMargin.TipFor(folded: true, bindings));

        foreach (var gesture in bindings.GesturesOf("script.fold").ToList()) bindings.Remove("script.fold", gesture);
        bindings.Add("script.unfold", Gesture.Parse("Ctrl+Alt+U"));

        Assert.Equal("Fold", FoldMargin.TipFor(folded: false, bindings));
        Assert.Equal(KeyLabels.Show("Unfold (Ctrl+Shift+] or Ctrl+Shift+Num + or Ctrl+Alt+U)"), FoldMargin.TipFor(folded: true, bindings));
    }

    [AvaloniaFact]
    public void AMenuGesture_IsShownWithTheKeyCaps()
    {
        var item = new MenuItem { Header = "Settings", InputGesture = new KeyGesture(Key.OemComma, KeyModifiers.Control) };
        var setNull = new MenuItem { Header = "Set NULL", InputGesture = new KeyGesture(Key.D0, KeyModifiers.Control) };
        var target = new Border { ContextMenu = new ContextMenu { ItemsSource = new[] { item, setNull } } };
        var window = new Window { Content = target, Width = 400, Height = 300 };
        window.Show();
        target.ContextMenu.Open(target);
        Dispatcher.UIThread.RunJobs();

        static string? Shown(MenuItem i) => i.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_InputGestureText").Text;
        Assert.Equal(KeyLabels.Show("Ctrl+,"), Shown(item));   // not Avalonia's "Ctrl+OemComma"
        Assert.Equal("Ctrl+0", Shown(setNull));   // not "Ctrl+D0"
        target.ContextMenu.Close();
        window.Close();
    }
}
