using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.Appearance;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests.Settings;

/// <summary>Headless tests of the Settings dialog and of the live effects of the settings (theme, accent, scale, density, zebra).</summary>
[Collection(GlobalSettingsCollection.Name)]
public class SettingsViewTests : IDisposable
{
    private readonly SettingsService _previous = SettingsService.Instance;

    public SettingsViewTests()
    {
        AppearanceApplier.ResetTracking();
        AppearanceApplier.Apply(new AppSettings());
    }

    public void Dispose()
    {
        AppearanceApplier.Apply(new AppSettings());
        AppearanceApplier.ResetTracking();
        SettingsService.Instance = _previous;
    }

    private static (SettingsService Service, SettingsViewModel Vm) NewService(string? page = null)
    {
        var service = new SettingsService(new AppSettings());
        SettingsService.Instance = service;
        service.Changed += s => AppearanceApplier.Apply(s);
        var ctx = new SettingsContext(service)
        {
            Upgrade = new OptionsViewModel(null, _ => null),
            AutoUpdateCheck = new(() => true, _ => { }),
            ShowFolders = new(() => true, _ => { }),
            MonospaceFonts = ["Consolas", "Cascadia Mono"],
        };
        return (service, new SettingsViewModel(ctx, page));
    }

    // The accent style paints the template presenter, not Button.Background.
    private static Color FillOf(Button button) =>
        ((ISolidColorBrush)button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First(p => p.Name == "PART_ContentPresenter").Background!).Color;

    private static T Brush<T>(string key, ThemeVariant variant) where T : class =>
        (T)(Application.Current!.TryGetResource(key, variant, out var v) ? v! : throw new InvalidOperationException(key));

    [AvaloniaFact]
    public void TheDialogOpensWithEveryPage_AndRendersEach()
    {
        var (_, vm) = NewService();
        var window = new SettingsDialog { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PageList");
        Assert.Equal(vm.Pages.Count, list.ItemCount);

        foreach (var page in vm.Pages)
        {
            vm.SelectedPage = page;
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(window.GetVisualDescendants().OfType<ContentControl>().FirstOrDefault(c => ReferenceEquals(c.Content, page)));
            Assert.True(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == page.Title && t.IsEffectivelyVisible && t.Classes.Contains("h1")),
                $"title of {page.Title}");
        }

        window.Close();
    }

    [AvaloniaFact]
    public void ThePageControlsFollowTheKindOfSetting()
    {
        var (_, vm) = NewService("appearance");
        var window = new SettingsDialog { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(AccentPalette.Presets.Count + 3 + 3, window.GetVisualDescendants().OfType<ToggleButton>().Count(t => t.Classes.Contains("segment") && t.IsEffectivelyVisible));
        var spin = Assert.Single(window.GetVisualDescendants().OfType<NumericUpDown>());
        Assert.Same(System.Globalization.NumberFormatInfo.InvariantInfo, spin.NumberFormat);   // "12.5" whatever the Windows culture

        vm.Select("editor");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(5, window.GetVisualDescendants().OfType<CheckBox>().Count());
        Assert.Single(window.GetVisualDescendants().OfType<ComboBox>(), c => c.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ClickingAChip_ChangesTheSetting()
    {
        var (service, vm) = NewService("appearance");
        var window = new SettingsDialog { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var dark = window.GetVisualDescendants().OfType<ToggleButton>().Single(t => t.Classes.Contains("segment") && t.IsEffectivelyVisible && (t.Content as StackPanel)?.Children.OfType<TextBlock>().Any(x => x.Text == "Dark") == true);
        dark.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ThemeChoice.Dark, service.Current.Appearance.Theme);
        window.Close();
    }

    [AvaloniaFact]
    public void SearchBox_NarrowsTheCategoryList()
    {
        var (_, vm) = NewService();
        var window = new SettingsDialog { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "SearchBox").Text = "tab size";
        Dispatcher.UIThread.RunJobs();

        var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PageList");
        Assert.Equal(1, list.ItemCount);
        Assert.Equal("Editor", vm.SelectedPage!.Title);
        window.Close();
    }

    [AvaloniaFact]
    public void Theme_Switch_RepaintsAControl()
    {
        var (service, _) = NewService();
        var box = new Border { Width = 40, Height = 40 };
        box.Bind(Border.BackgroundProperty, box.GetResourceObservable("DbxContentBg"));
        var window = new Window { Content = box, Width = 100, Height = 100 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        service.Update(s => s with { Appearance = s.Appearance with { Theme = ThemeChoice.Light } });
        Dispatcher.UIThread.RunJobs();
        var light = ((ISolidColorBrush)box.Background!).Color;
        service.Update(s => s with { Appearance = s.Appearance with { Theme = ThemeChoice.Dark } });
        Dispatcher.UIThread.RunJobs();
        var dark = ((ISolidColorBrush)box.Background!).Color;

        Assert.Equal(Colors.White, light);
        Assert.NotEqual(light, dark);
        Assert.Equal(ThemeVariant.Dark, Application.Current!.RequestedThemeVariant);

        service.Update(s => s with { Appearance = s.Appearance with { Theme = ThemeChoice.System } });
        Assert.Equal(ThemeVariant.Default, Application.Current.RequestedThemeVariant);
        window.Close();
    }

    [AvaloniaFact]
    public void Accent_Switch_RepaintsThePrimaryButton_InBothThemes()
    {
        var (service, _) = NewService();
        var button = new Button { Content = "Go", Classes = { "accent" } };
        var window = new Window { Content = button, Width = 200, Height = 100 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var before = FillOf(button);

        service.Update(s => s with { Appearance = s.Appearance with { Accent = AccentPreset.Green } });
        Dispatcher.UIThread.RunJobs();
        var green = FillOf(button);

        Assert.NotEqual(before, green);
        Assert.Equal(Color.Parse(AccentPalette.For(AccentPreset.Green, dark: false).ButtonBg), green);
        Assert.Equal(Color.Parse(AccentPalette.For(AccentPreset.Green, dark: true).ButtonBg), Brush<ISolidColorBrush>("DbxAccentButtonBg", ThemeVariant.Dark).Color);

        service.Update(s => s with { Appearance = s.Appearance with { Accent = AccentPreset.Blue } });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, FillOf(button));   // Blue puts the original palette back
        window.Close();
    }

    [AvaloniaFact]
    public void Accent_AlsoTintsTheRowSelection_AndBlueRestoresIt()
    {
        var (service, _) = NewService();
        var original = Brush<ISolidColorBrush>("DbxRowSelected", ThemeVariant.Light).Color;

        service.Update(s => s with { Appearance = s.Appearance with { Accent = AccentPreset.Orange } });
        var orange = Brush<ISolidColorBrush>("DbxRowSelected", ThemeVariant.Light).Color;
        service.Update(s => s with { Appearance = s.Appearance with { Accent = AccentPreset.Blue } });

        Assert.NotEqual(original, orange);
        Assert.True(orange.R > orange.B, "an orange tint is warm");
        Assert.Equal(original, Brush<ISolidColorBrush>("DbxRowSelected", ThemeVariant.Light).Color);
    }

    [AvaloniaFact]
    public void Density_SetsTheGridAndTreeRowHeights()
    {
        var (service, _) = NewService();

        service.Update(s => s with { Appearance = s.Appearance with { Density = GridDensity.Compact } });
        Assert.Equal(24d, Application.Current!.Resources["DbxGridRowHeight"]);
        Assert.Equal(22d, Application.Current.Resources["TreeViewItemMinHeight"]);

        service.Update(s => s with { Appearance = s.Appearance with { Density = GridDensity.Spacious } });
        Assert.Equal(32d, Application.Current.Resources["DbxGridRowHeight"]);

        service.Update(s => s with { Appearance = s.Appearance with { Density = GridDensity.Comfortable } });
        Assert.Equal(28d, Application.Current.Resources["DbxGridRowHeight"]);
    }

    [AvaloniaFact]
    public void Zebra_Off_MakesTheStripeTransparent_OnRestoresIt()
    {
        var (service, _) = NewService();
        var stripe = Brush<ISolidColorBrush>("DbxGridZebra", ThemeVariant.Light).Color;

        service.Update(s => s with { Results = s.Results with { Zebra = false } });
        Assert.Equal(Colors.Transparent, Brush<ISolidColorBrush>("DbxGridZebra", ThemeVariant.Light).Color);
        Assert.Equal(Colors.Transparent, Brush<ISolidColorBrush>("DbxGridZebra", ThemeVariant.Dark).Color);

        service.Update(s => s with { Results = s.Results with { Zebra = true } });
        Assert.Equal(stripe, Brush<ISolidColorBrush>("DbxGridZebra", ThemeVariant.Light).Color);
    }

    [AvaloniaFact]
    public void FontsAndSizes_AreResources()
    {
        var (service, _) = NewService();

        service.Update(s => s with
        {
            Editor = s.Editor with { FontFamily = "Cascadia Mono", FontSize = 17 },
            Results = s.Results with { GridFontSize = 15 },
        });

        var resources = Application.Current!.Resources;
        Assert.Equal(17d, resources["DbxEditorFontSize"]);
        Assert.Equal(15d, resources["DbxGridFontSize"]);
        Assert.StartsWith("Cascadia Mono", ((FontFamily)resources["DbxEditorFont"]!).Name);

        service.Update(s => s with { Editor = s.Editor with { FontFamily = "" } });
        Assert.Equal(["Cascadia Mono", "Consolas"], ((FontFamily)resources["DbxEditorFont"]!).FamilyNames.ToArray());   // the default stack
    }

    [AvaloniaFact]
    public void UiScale_ScalesTheWindowContent_WithoutClipping()
    {
        var (service, _) = NewService();
        var panel = new Border { Width = 200, Height = 100, Name = "Probe" };
        var window = new Window { Content = panel, Width = 800, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var before = panel.Bounds;

        service.Update(s => s with { Appearance = s.Appearance with { UiScalePercent = 150 } });
        Dispatcher.UIThread.RunJobs();

        var transformed = panel.TransformToVisual(window)!.Value;
        var corner = new Point(200, 100).Transform(transformed);
        Assert.Equal(300, corner.X - new Point(0, 0).Transform(transformed).X, 0.5);
        Assert.Equal(before.Size, panel.Bounds.Size);   // layout size is unchanged: the content is scaled as a whole
        Assert.Same(window, panel.GetVisualAncestors().OfType<Window>().First());
        Assert.Contains(panel.GetVisualAncestors(), a => a is LayoutTransformControl);

        service.Update(s => s with { Appearance = s.Appearance with { UiScalePercent = 100 } });
        window.Close();
    }

    [AvaloniaFact]
    public void ScriptEditor_FollowsTheEditorSettingsLive()
    {
        var (service, _) = NewService();
        var view = new ScriptTabView();
        var window = new Window { Content = view, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var editor = view.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single();
        Assert.True(editor.ShowLineNumbers);
        Assert.False(editor.WordWrap);

        service.Update(s => s with { Editor = s.Editor with { LineNumbers = false, WordWrap = true, ShowWhitespace = true, TabSize = 2, HighlightCurrentLine = false } });
        Dispatcher.UIThread.RunJobs();

        Assert.False(editor.ShowLineNumbers);
        Assert.True(editor.WordWrap);
        Assert.True(editor.Options.ShowSpaces);
        Assert.True(editor.Options.ShowTabs);
        Assert.Equal(2, editor.Options.IndentationSize);
        Assert.False(editor.Options.HighlightCurrentLine);

        service.Update(s => s with { Editor = s.Editor with { FontSize = 20 } });
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(20, editor.FontSize);
        window.Close();
    }

    [AvaloniaFact]
    public void ANewScriptEditor_StartsFromTheCurrentSettings()
    {
        var (service, _) = NewService();
        service.Update(s => s with { Editor = s.Editor with { LineNumbers = false, TabSize = 8 } });
        var view = new ScriptTabView();
        var window = new Window { Content = view, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var editor = view.GetVisualDescendants().OfType<AvaloniaEdit.TextEditor>().Single();

        Assert.False(editor.ShowLineNumbers);
        Assert.Equal(8, editor.Options.IndentationSize);
        window.Close();
    }

    // ---- Shortcuts page ----

    private static (SettingsDialog Window, ShortcutsSettingsPage Page) OpenShortcuts()
    {
        var (_, vm) = NewService("shortcuts");
        var window = new SettingsDialog { DataContext = vm };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, (ShortcutsSettingsPage)vm.SelectedPage!);
    }

    private static ShortcutCaptureBox BoxOf(Window window, ShortcutRowViewModel row) =>
        window.GetVisualDescendants().OfType<ShortcutCaptureBox>().Single(b => ReferenceEquals(b.DataContext, row));

    [AvaloniaFact]
    public void Page_ClickingTheKeyBox_CapturesAndAssigns()
    {
        var (window, page) = OpenShortcuts();
        var row = page.Row("go.table")!;
        var box = BoxOf(window, row);

        ShortcutCaptureTests.Click(window, box);
        Assert.True(row.IsCapturing);
        Assert.Equal("Press keys...", box.ShownText);

        window.KeyPressQwerty(PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Alt);
        window.KeyReleaseQwerty(PhysicalKey.E, RawInputModifiers.Control | RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["Ctrl+T", "Ctrl+Alt+E"], row.Gestures.Select(g => g.Text));
        Assert.False(row.IsCapturing);
        Assert.False(box.IsCapturing);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            t => t.Text == "On some keyboards (AZERTY for one) this combination types a character." && t.IsEffectivelyVisible);
        // The list is not rebuilt under the user: the same box keeps the focus.
        Assert.Same(box, BoxOf(window, row));
        Assert.True(box.IsFocused);
        window.Close();
    }

    [AvaloniaFact]
    public void Page_StartingCaptureOnAnotherRow_EndsTheFirst()
    {
        var (window, page) = OpenShortcuts();
        var first = BoxOf(window, page.Row("go.table")!);
        var second = BoxOf(window, page.Row("go.search")!);

        ShortcutCaptureTests.Click(window, first);
        ShortcutCaptureTests.Click(window, second);

        Assert.False(first.IsCapturing);
        Assert.False(page.Row("go.table")!.IsCapturing);
        Assert.True(second.IsCapturing);
        Assert.True(page.Row("go.search")!.IsCapturing);
        window.Close();
    }


    [AvaloniaFact]
    public void Page_ClickingElsewhere_EndsTheCapture()
    {
        var (window, page) = OpenShortcuts();
        var row = page.Row("go.table")!;
        var box = BoxOf(window, row);
        ShortcutCaptureTests.Click(window, box);
        Assert.True(box.IsCapturing);

        // A click on text (nothing focusable there) must not leave the box recording the next key.
        var description = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == row.Description);
        ShortcutCaptureTests.Click(window, description);

        Assert.False(box.IsCapturing);
        Assert.False(row.IsCapturing);
        window.Close();
    }

    [AvaloniaFact]
    public void Page_WhileCapturing_ARefusedKeyEndsWithAMessage_EscapeEnds_AndTabIsSwallowed()
    {
        var (window, page) = OpenShortcuts();
        var row = page.Row("go.table")!;
        var box = BoxOf(window, row);
        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
        }

        // A bare letter would steal typing: the validator refuses it, the capture ends, the row says why.
        ShortcutCaptureTests.Click(window, box);
        Press(PhysicalKey.A);
        Assert.False(row.IsCapturing);
        Assert.False(string.IsNullOrEmpty(row.Message));
        Assert.Equal(["Ctrl+T"], row.Gestures.Select(g => g.Text));

        ShortcutCaptureTests.Click(window, box);
        Assert.True(row.IsCapturing);
        Press(PhysicalKey.Escape);
        Assert.False(row.IsCapturing);
        Assert.True(window.IsVisible);

        // Tab is recorded (and refused), not used to move on: the box keeps the focus.
        ShortcutCaptureTests.Click(window, box);
        Press(PhysicalKey.Tab);
        Assert.True(box.IsFocused);
        Assert.False(row.IsCapturing);
        Assert.False(string.IsNullOrEmpty(row.Message));
        window.Close();
    }
    [AvaloniaFact]
    public void Page_FixedRow_HasNoCaptureBox()
    {
        var (window, page) = OpenShortcuts();
        var visibleBoxes = window.GetVisualDescendants().OfType<ShortcutCaptureBox>().Where(b => b.IsEffectivelyVisible).ToList();

        var fixedRows = page.VisibleSections.SelectMany(s => s.Rows).Where(r => r.IsFixed).ToList();
        Assert.NotEmpty(fixedRows);
        Assert.DoesNotContain(visibleBoxes, b => b.DataContext is ShortcutRowViewModel { IsFixed: true });
        Assert.All(page.VisibleSections.SelectMany(s => s.Rows).Where(r => !r.IsFixed),
            r => Assert.Contains(visibleBoxes, b => ReferenceEquals(b.DataContext, r)));
        window.Close();
    }

    [AvaloniaFact]
    public void Page_EveryIconOnlyButton_HasANameAndATooltip()
    {
        var (window, page) = OpenShortcuts();
        Dispatcher.UIThread.RunJobs();
        var view = window.GetVisualDescendants().OfType<ShortcutsPageView>().Single();

        var iconOnly = view.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && !b.GetVisualDescendants().OfType<TextBlock>().Any(t => !string.IsNullOrEmpty(t.Text)))
            .ToList();
        Assert.NotEmpty(iconOnly);
        Assert.All(iconOnly, b =>
        {
            Assert.False(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(b)), "button without a name");
            Assert.NotNull(ToolTip.GetTip(b));
            if (!b.IsEffectivelyEnabled) Assert.True(ToolTip.GetShowOnDisabled(b), "a disabled button says why");
        });
        Assert.Contains(iconOnly, b => Avalonia.Automation.AutomationProperties.GetName(b) == "Remove Ctrl+T");

        var boxes = view.GetVisualDescendants().OfType<ShortcutCaptureBox>().Where(b => b.IsEffectivelyVisible).ToList();
        Assert.All(boxes, b =>
        {
            Assert.False(string.IsNullOrWhiteSpace(Avalonia.Automation.AutomationProperties.GetName(b)));
            Assert.NotNull(ToolTip.GetTip(b));
        });
        window.Close();
    }
}
