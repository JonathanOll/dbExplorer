using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Tests;

/// <summary>
/// The shortcuts shown to the user (F1 card, welcome page, script flyout, palette, messages) are generated from the catalogue
/// and the live key bindings. The class swaps the global settings, so it runs alone.
/// </summary>
[Collection(GlobalSettingsCollection.Name)]
public class ShortcutLabelsTests : ShellTestBase, IDisposable
{
    private readonly SettingsService _previous = SettingsService.Instance;

    public ShortcutLabelsTests() => SettingsService.Instance = new SettingsService(new AppSettings());

    public new void Dispose()
    {
        SettingsService.Instance = _previous;
        base.Dispose();
    }

    private static KeyBindingService NewService() => new(new SettingsService(new AppSettings()));

    private static void Rebind(KeyBindingService bindings, string id, params string[] to)
    {
        foreach (var gesture in bindings.GesturesOf(id).ToList()) bindings.Remove(id, gesture);
        foreach (var text in to) bindings.Add(id, Gesture.Parse(text));
    }

    private static string DocsText() => File.ReadAllText(Path.Combine(RepoRoot(), "docs", "shortcuts.md"));

    // The table rows of the first table (the defaults): the Shortcut cell and the Where cell. A key mentioned in a sentence, or in
    // the row of another screen, does not count: the row must hold the key in its first cell and name the command's screen.
    private static bool DocsHasRow(string docs, ShortcutScope scope, string key)
    {
        string[] screens = scope switch
        {
            ShortcutScope.Global => [""],
            ShortcutScope.ScriptEditor => ["script"],
            ShortcutScope.TableTab => ["table"],
            ShortcutScope.Grid => ["grid"],
            ShortcutScope.Navigator => ["navigator"],
            ShortcutScope.Diagram => ["diagram"],
            ShortcutScope.Plan => ["plan"],
            ShortcutScope.Compare => ["comparison"],
            ShortcutScope.ClaudePanel => ["claude panel"],
            ShortcutScope.ActionTab => ["action tab"],
            _ => ["overlay", "palette"],
        };
        var table = docs.Split("\n## ")[0];
        foreach (var line in table.Split('\n').Where(l => l.StartsWith("| `", StringComparison.Ordinal)))
        {
            var cells = line.Trim().Trim('|').Split(" | ");
            if (cells.Length < 3 || !cells[0].Contains($"`{key}`", StringComparison.Ordinal)) continue;
            if (screens.Any(w => cells[1].Contains(w, StringComparison.OrdinalIgnoreCase))) return true;
        }
        return false;
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "DbExplorer.sln"))) return dir.FullName;
        throw new InvalidOperationException("repository root not found");
    }

    private static AppCommand Find(MainViewModel main, string id) => main.Registry.Snapshot().Single(c => c.Id == id);

    private static bool HasRow(IEnumerable<ShortcutItem> rows, string description, IEnumerable<string> keys) =>
        rows.Any(r => r.Text == description && keys.All(k => r.Keys.Split(" / ").Contains(k)));

    private static List<ShortcutItem> Flyout(KeyBindingService bindings) =>
        [.. ShortcutCatalog.FlyoutFor(bindings).Select(s => new ShortcutItem(s.Keys, s.Label))];

    // ---- the one agreement test ----

    [Fact]
    public void GeneratedLists_ContainEveryDefault()
    {
        var bindings = NewService();
        var card = ShortcutCatalog.SectionsFor(bindings).SelectMany(s => s.Items).ToList();
        var flyout = Flyout(bindings);
        var docs = DocsText();
        var problems = new List<string>();

        // Ctrl+1 to 9 is one row (see ResultTabs_AreOneRowWhileTheyKeepTheirDefaults); a fixed key that only reserves itself
        // (Ctrl+Z, the menu mnemonics) is not on the card (see TheCard_UnderDefaults_HasNoEditingKeys), but docs/shortcuts.md has it.
        foreach (var command in ShortcutCatalogue.All.Where(c => c.Display is null && c.Defaults.Count > 0
                     && !c.Id.StartsWith("script.result-tab-", StringComparison.Ordinal)))
        {
            var description = command.Description ?? command.Title;
            var keys = command.Defaults.Select(GestureKeys.UsText).ToList();
            if (command.InCard && !HasRow(card, description, keys)) problems.Add($"{command.Id}: no F1 row '{description}' with {string.Join(", ", keys)}");
            if (command.InCard && command.Scope == ShortcutScope.ScriptEditor && !HasRow(flyout, description, keys))
                problems.Add($"{command.Id}: no flyout row '{description}' with {string.Join(", ", keys)}");
            if (!DocsHasRow(docs, command.Scope, keys[0])) problems.Add($"{command.Id}: docs/shortcuts.md has no row of {command.Scope} with `{keys[0]}`");
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void DisplayEntries_AreShownAsTheirText()
    {
        var bindings = NewService();
        var card = ShortcutCatalog.SectionsFor(bindings).SelectMany(s => s.Items).ToList();
        var flyout = Flyout(bindings);

        foreach (var command in ShortcutCatalogue.All.Where(c => c.Display is not null && c.InCard))
        {
            Assert.Contains(card, r => r.Keys == command.Display && r.Text == command.Description);
            if (command.Scope == ShortcutScope.ScriptEditor) Assert.Contains(flyout, r => r.Keys == command.Display && r.Text == command.Description);
        }
        Assert.Contains(card, r => r.Keys == "Ctrl+K, Ctrl+L");
        Assert.Contains(card, r => r.Keys == "Mouse wheel");
        Assert.Contains(card, r => r.Keys == "Right-click");
    }

    [Fact]
    public void TheCard_KeepsTodaysSectionsInOrder()
    {
        var titles = ShortcutCatalog.SectionsFor(NewService()).Select(s => s.Title).ToList();

        Assert.Equal(
            ["Navigate", "Tabs", "Table", "Script", "Action tab", "Claude panel", "Execution plan", "ER diagram", "Result and data grids",
             "Result comparison", "Linked databases", "Search box", "Command palette", "Help"],
            titles);
    }

    [Fact]
    public void TheCard_UnderDefaults_HasNoEditingKeys_AndKeepsTodaysOrder()
    {
        var bindings = NewService();
        var sections = ShortcutCatalog.SectionsFor(bindings);
        var card = sections.SelectMany(s => s.Items).ToList();
        var flyout = Flyout(bindings);

        // Keys every editor or menu bar has are reserved, not listed.
        foreach (var keys in new[] { "Ctrl+Z", "Ctrl+X", "Ctrl+V", "Ctrl+A", "Ctrl+Insert", "Ctrl+Backspace", "Ctrl+Home", "Ctrl+K", "Alt+F4", "Alt+F", "Alt+Right", "Alt+Enter", "Insert" })
        {
            Assert.DoesNotContain(card, r => r.Keys == keys);
            Assert.DoesNotContain(flyout, r => r.Keys == keys);
        }
        Assert.DoesNotContain(card, r => r.Text.StartsWith("First key of the two-key chords", StringComparison.Ordinal));
        Assert.DoesNotContain(sections, s => s.Title == "Menus");
        Assert.Contains(card, r => r.Keys == "Tab / Shift+Tab" && r.Text == "Indent or outdent the selected lines");

        // The first rows of a section read as before.
        string First(string title) => sections.Single(s => s.Title == title).Items[0].Keys;
        Assert.Equal("Ctrl+Shift+K", First("Navigate"));
        Assert.Equal("Ctrl+N", First("Tabs"));
        Assert.Equal("F5", First("Table"));
        Assert.Equal("Ctrl+Enter", First("Script"));
        Assert.Equal("Mouse wheel", First("Execution plan"));
        Assert.Equal("Mouse wheel", First("ER diagram"));
        Assert.Equal("Drag / Alt+click / Shift+arrows", First("Result and data grids"));
        Assert.Equal("Ctrl+,", First("Help"));
        Assert.Equal(["F5", "Ctrl+L", "F2"], sections.Single(s => s.Title == "Table").Items.Take(3).Select(i => i.Keys.Split(" / ")[0]));
    }

    [Fact]
    public void StopTheRun_ShowsOneBreakKey_AndStillMentionsEsc()
    {
        var bindings = NewService();

        var card = ShortcutCatalog.SectionsFor(bindings).SelectMany(s => s.Items).Single(r => r.Text.StartsWith("Stop the run", StringComparison.Ordinal) && r.Keys != "Esc");
        var flyout = Flyout(bindings).Single(r => r.Text.StartsWith("Stop the run", StringComparison.Ordinal) && r.Keys != "Esc");

        Assert.Equal("Ctrl+Break", card.Keys);   // Ctrl+Pause and Ctrl+Cancel are the same key cap
        Assert.Equal("Ctrl+Break", flyout.Keys);
        Assert.Contains("Esc", card.Text, StringComparison.Ordinal);
        Assert.Contains("Esc", flyout.Text, StringComparison.Ordinal);
        Assert.Equal("Ctrl+Break", Find(NewMain(), "script.stop").Shortcut);   // the first gesture; Esc is a fixed key of the editor
    }

    [Fact]
    public void ResultTabs_AreOneRowWhileTheyKeepTheirDefaults()
    {
        var bindings = NewService();

        var card = ShortcutCatalog.SectionsFor(bindings).SelectMany(s => s.Items).ToList();
        Assert.Single(card, r => r.Keys == "Ctrl+1 to 9");
        Assert.Single(ShortcutCatalog.FlyoutFor(bindings), s => s.Keys == "Ctrl+1 to 9");
        Assert.DoesNotContain(card, r => r.Text == "Open result tab 3");

        Rebind(bindings, "script.result-tab-3", "Ctrl+Alt+D3");

        var rows = ShortcutCatalog.SectionsFor(bindings).SelectMany(s => s.Items).ToList();
        Assert.DoesNotContain(rows, r => r.Keys == "Ctrl+1 to 9");
        Assert.Contains(rows, r => r.Text == "Open result tab 3" && r.Keys == "Ctrl+Alt+3");
        Assert.Equal(9, rows.Count(r => r.Text.StartsWith("Open result tab ", StringComparison.Ordinal)));
    }

    // ---- rebinding and unassigning ----

    [Fact]
    public void Rebound_ShowsInTheCardTheFlyoutAndThePalette()
    {
        var bindings = KeyBindingService.Current;
        Rebind(bindings, "go.table", "Ctrl+P");
        Rebind(bindings, "script.format", "Ctrl+Alt+J");
        var main = NewMain();

        Assert.Contains(ShortcutCatalog.Sections.SelectMany(s => s.Items), i => i.Keys == "Ctrl+P" && i.Text.Contains("table or object of the selected"));
        Assert.Contains(ShortcutCatalog.Highlights, i => i.Keys == "Ctrl+P");
        Assert.DoesNotContain(ShortcutCatalog.Highlights, i => i.Keys == "Ctrl+T");
        Assert.Equal("Ctrl+P", Find(main, "go.table").Shortcut);

        Assert.Contains(ScriptTabKeys.Shortcuts, s => s.Keys == "Ctrl+Alt+J" && s.Label.StartsWith("Format", StringComparison.Ordinal));
        Assert.DoesNotContain(ScriptTabKeys.Shortcuts, s => s.Keys.Split(" / ").Contains("Ctrl+Shift+F"));
        Assert.Equal("Ctrl+Alt+J", Find(main, "script.format").Shortcut);
    }

    [Fact]
    public void Unassigned_IsOmittedFromTheCardAndFlyout_AndHasNoPaletteKeyCap()
    {
        var bindings = KeyBindingService.Current;
        Rebind(bindings, "go.table");
        Rebind(bindings, "script.format");
        var main = NewMain();

        var card = ShortcutCatalog.Sections.SelectMany(s => s.Items).ToList();
        Assert.DoesNotContain(card, i => i.Text == "Go to a table or object of the selected connection");
        Assert.DoesNotContain(card, i => i.Text == "Format the selection, or the whole script" && i.Keys.StartsWith("Ctrl+Shift", StringComparison.Ordinal));
        Assert.DoesNotContain(ShortcutCatalog.Highlights, i => i.Text.Contains("selected connection"));
        Assert.DoesNotContain(ScriptTabKeys.Shortcuts, s => s.Keys.Split(" / ").Contains("Ctrl+Shift+F"));
        Assert.DoesNotContain(card, i => i.Keys.Length == 0);

        Assert.Null(Find(main, "go.table").Shortcut);
        Assert.Null(Find(main, "script.format").Shortcut);
    }

    [Fact]
    public void UnassigningEveryCommandOfASection_DropsTheSection()
    {
        var bindings = NewService();
        Rebind(bindings, "tab.next-database");
        Rebind(bindings, "tab.previous-database");

        Assert.DoesNotContain(ShortcutCatalog.SectionsFor(bindings), s => s.Title == "Linked databases");
    }

    [Fact]
    public void Highlights_AreAllInTheFullList()
    {
        var all = ShortcutCatalog.Sections.SelectMany(s => s.Items).Select(i => i.Keys).ToHashSet();

        Assert.Equal(6, ShortcutCatalog.Highlights.Count);
        Assert.All(ShortcutCatalog.Highlights, h => Assert.Contains(h.Keys, all));
    }

    [Fact]
    public void TheLists_FollowASettingsChange_AndASettingsSwap()
    {
        var first = KeyBindingService.Current;
        var before = ShortcutCatalog.Sections;
        Assert.Same(before, ShortcutCatalog.Sections);   // cached while nothing changes

        Rebind(first, "go.table", "Ctrl+P");
        Assert.NotSame(before, ShortcutCatalog.Sections);
        Assert.Contains(ShortcutCatalog.Highlights, i => i.Keys == "Ctrl+P");

        // A new settings instance (a test, or a reload) never reads the lists of the old one.
        SettingsService.Instance = new SettingsService(new AppSettings());
        Assert.Contains(ShortcutCatalog.Highlights, i => i.Keys == "Ctrl+T");
        Assert.DoesNotContain(ShortcutCatalog.Highlights, i => i.Keys == "Ctrl+P");
    }

    // ---- the palette and the messages ----

    [Theory]
    [InlineData("file.exit", "Alt+F4")]
    [InlineData("table.review-save", "Ctrl+S")]
    [InlineData("grid.copy", "Ctrl+C")]
    [InlineData("grid.copy-headers", "Ctrl+Shift+C")]
    [InlineData("grid.advanced-copy", "Ctrl+Alt+C")]
    [InlineData("grid.export", "Ctrl+E")]
    [InlineData("table.next-page", "Alt+Right")]
    [InlineData("script.stop", "Ctrl+Break")]
    [InlineData("app.settings", "Ctrl+,")]
    [InlineData("tab.reopen", "Ctrl+Shift+T")]
    public void PaletteRows_ShowTheKeyOfTheirCatalogueEntry(string id, string key)
    {
        Assert.Equal(key, Find(NewMain(), id).Shortcut);
    }

    [Fact]
    public void PaletteRows_WithoutACatalogueEntry_HaveNoKeyCap()
    {
        var main = NewMain();

        Assert.Null(Find(main, "table.count").Shortcut);
        Assert.Null(Find(main, "file.recent-script").Shortcut);
        Assert.Null(Find(main, "plan.zoom-reset").Shortcut);   // Ctrl+0 fits the plan, this row sets 100%
    }

    [Fact]
    public void EveryPaletteRowWithAKey_IsACatalogueCommand()
    {
        var main = NewMain();
        var unknown = main.Registry.Snapshot().Where(c => c.Shortcut is not null && !ShortcutCatalogue.IsKnown(c.Id)).Select(c => c.Id);

        Assert.Empty(unknown);
    }

    [Fact]
    public void StatusMessages_DropTheParenthesis_WhenUnassigned()
    {
        var bindings = KeyBindingService.Current;
        var main = NewMain();

        Assert.EndsWith(" (Ctrl+Enter)", ScriptTabViewModel.RunCueTip);
        main.JumpToColumn();
        Assert.Equal("Open a table first, then press Ctrl+L to jump to one of its columns.", main.Status.Message);

        Rebind(bindings, "script.run-statement");
        Rebind(bindings, "table.jump-column");

        Assert.Equal("Run this statement", ScriptTabViewModel.RunCueTip);
        main.JumpToColumn();
        Assert.Equal("Open a table first.", main.Status.Message);
    }

    [Fact]
    public void KeyHint_WritesTheKeyOfTheCommand_OrNothing()
    {
        var bindings = NewService();

        Assert.Equal(" (Ctrl+N)", KeyHint.Suffix(bindings, "file.new-script"));
        Assert.Equal(", then press Ctrl+N.", KeyHint.ThenPress(bindings, "file.new-script"));
        Assert.Equal(", then press Ctrl+N to start.", KeyHint.ThenPress(bindings, "file.new-script", " to start"));

        Rebind(bindings, "file.new-script");

        Assert.Equal("", KeyHint.Suffix(bindings, "file.new-script"));
        Assert.Equal(".", KeyHint.ThenPress(bindings, "file.new-script", " to start"));
        Assert.Equal("", KeyHint.Suffix(bindings, "no.such.command"));
    }

    [Fact]
    public void KeyHint_WritesTheKeyAsTheLayoutPrintsIt()
    {
        // The US text of "Ctrl+/" is "Ctrl+/"; on AZERTY the same key prints ":".
        var azerty = new KeyLabels(vk => vk == 0xBF ? ':' : ' ');
        var bindings = NewService();

        Assert.Equal(" (Ctrl+:)", KeyHint.Suffix(bindings, "script.toggle-comment", azerty));
        Assert.Equal(", then press Ctrl+: to comment.", KeyHint.ThenPress(bindings, "script.toggle-comment", " to comment", azerty));
        Assert.Equal(" (Ctrl+N)", KeyHint.Suffix(bindings, "file.new-script", azerty));
    }

    // ---- the views: menus, tooltips and key caps follow the bindings while they are shown ----

    private static void Settle() => Dispatcher.UIThread.RunJobs();

    private static T Bound<T>(T target, AvaloniaProperty property, MarkupExtension extension) where T : AvaloniaObject
    {
        var value = extension.ProvideValue(null!);
        if (value is IBinding binding) target.Bind(property, binding);
        else target.SetValue(property, value);
        return target;
    }

    private static string? Shown(MenuItem item) =>
        item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_InputGestureText").Text;

    private static Window ShowMenu(params MenuItem[] items)
    {
        var target = new Border { ContextMenu = new ContextMenu { ItemsSource = items } };
        var window = new Window { Content = target, Width = 400, Height = 300 };
        window.Show();
        target.ContextMenu.Open(target);
        Settle();
        return window;
    }

    [AvaloniaFact]
    public void TheDottedIndexer_BindsAndRefreshes()
    {
        // The question the extensions rest on: a "." inside the indexer argument, and a refresh on PropertyChanged("Item")
        // (Avalonia ignores WPF's "Item[]").
        var bindings = KeyBindingService.Current;
        var text = new TextBlock();
        text.Bind(TextBlock.TextProperty, new Binding("Texts[file.new-script]") { Source = bindings });
        var window = new Window { Content = text };
        window.Show();
        Settle();
        Assert.Equal("Ctrl+N", text.Text);

        Rebind(bindings, "file.new-script", "Ctrl+Shift+N");
        Settle();

        Assert.Equal("Ctrl+Shift+N", text.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void MenuItem_ShowsTheCurrentGesture_AndUpdatesLive()
    {
        var window = new MainWindow { DataContext = NewMain(), Width = 1200, Height = 700 };
        window.Show();
        Settle();
        var file = window.FindControl<Menu>("MainMenu")!.Items.OfType<MenuItem>().First();
        file.Open();
        Settle();
        var item = file.Items.OfType<MenuItem>().Single(i => i.Header as string == "New SQL script");
        Assert.Equal(KeyLabels.Show("Ctrl+N"), Shown(item));

        Rebind(KeyBindingService.Current, "file.new-script", "Ctrl+Shift+N");
        Settle();

        Assert.Equal(KeyLabels.Show("Ctrl+Shift+N"), Shown(item));   // the open menu repaints, no reopen
        file.Close();
        window.Close();
    }

    [Fact]
    public void NoMatchText_NamesTheCurrentKey_AndSaysNothingOfAKeyWhenUnassigned()
    {
        var main = NewMain();
        var raised = new List<string?>();
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Contains("then press Ctrl+Shift+P to search every cached table", main.NoMatchText);

        Rebind(KeyBindingService.Current, "go.table-anywhere", "Ctrl+Alt+Y");
        Assert.Contains(nameof(MainViewModel.NoMatchText), raised);
        Assert.Contains("Ctrl+Alt+Y", main.NoMatchText);
        Assert.DoesNotContain("Ctrl+Shift+P", main.NoMatchText);

        Rebind(KeyBindingService.Current, "go.table-anywhere");
        Assert.DoesNotContain("Ctrl", main.NoMatchText);
        Assert.DoesNotContain("()", main.NoMatchText);
        Assert.EndsWith("you opened.", main.NoMatchText);
    }

    [Fact]
    public void ShortcutHighlights_FollowARebind()
    {
        var main = NewMain();
        var raised = new List<string?>();
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Contains(main.ShortcutHighlights, i => i.Keys == "Ctrl+T");

        Rebind(KeyBindingService.Current, "go.table", "Ctrl+P");

        Assert.Contains(nameof(MainViewModel.ShortcutHighlights), raised);
        Assert.Contains(main.ShortcutHighlights, i => i.Keys == "Ctrl+P");
        Assert.DoesNotContain(main.ShortcutHighlights, i => i.Keys == "Ctrl+T");
    }

    [AvaloniaFact]
    public void WelcomeShortcutList_AndTheNoMatchSentence_RepaintAfterARebind()
    {
        var window = new MainWindow { DataContext = NewMain(), Width = 1200, Height = 700 };
        window.Show();
        Settle();
        IEnumerable<string?> Texts() => window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text);
        Assert.Contains(Texts(), t => t == KeyLabels.Show("Ctrl+T"));
        Assert.Contains(Texts(), t => t is not null && t.Contains("every cached table") && t.Contains(KeyLabels.Show("Ctrl+Shift+P")));

        Rebind(KeyBindingService.Current, "go.table", "Ctrl+P");
        Rebind(KeyBindingService.Current, "go.table-anywhere", "Ctrl+Alt+Y");
        Settle();

        Assert.Contains(Texts(), t => t == KeyLabels.Show("Ctrl+P"));
        Assert.DoesNotContain(Texts(), t => t == KeyLabels.Show("Ctrl+T"));
        Assert.Contains(Texts(), t => t is not null && t.Contains("every cached table") && t.Contains(KeyLabels.Show("Ctrl+Alt+Y")));
        window.Close();
    }

    [AvaloniaFact]
    public void MenuItem_WithSeveralGestures_ShowsTheFirst()
    {
        var item = Bound(new MenuItem { Header = "Toggle line comment" }, MenuItem.InputGestureProperty, new ShortcutGestureExtension("script.toggle-comment"));
        var window = ShowMenu(item);

        Assert.Equal(new KeyGesture(Key.OemQuestion, KeyModifiers.Control), item.InputGesture);
        // Not the numpad one. The text is the menu template's own: its TemplateBinding outranks the layout-aware style.
        Assert.Equal("Ctrl+/", Shown(item));
        window.Close();
    }

    [AvaloniaFact]
    public void MenuItem_Unassigned_ShowsNoGestureText()
    {
        var bindings = KeyBindingService.Current;
        Rebind(bindings, "file.new-script");
        var item = Bound(new MenuItem { Header = "New SQL script" }, MenuItem.InputGestureProperty, new ShortcutGestureExtension("file.new-script"));
        var window = ShowMenu(item);

        Assert.Null(item.InputGesture);
        Assert.True(string.IsNullOrEmpty(Shown(item)));

        Rebind(bindings, "file.new-script", "Ctrl+N");
        Settle();
        Assert.Equal(new KeyGesture(Key.N, KeyModifiers.Control), item.InputGesture);
        window.Close();
    }

    [AvaloniaFact]
    public void ToolTip_Unassigned_HasNoParentheses()
    {
        var button = Bound(new Button(), ToolTip.TipProperty, new ShortcutTextExtension("New SQL script", "file.new-script"));
        var window = new Window { Content = button };
        window.Show();
        Settle();
        Assert.Equal("New SQL script (Ctrl+N)", ToolTip.GetTip(button));

        Rebind(KeyBindingService.Current, "file.new-script");
        Settle();

        Assert.Equal("New SQL script", ToolTip.GetTip(button));
        window.Close();
    }

    [AvaloniaFact]
    public void KbdHint_Unassigned_IsHidden()
    {
        var text = Bound(new TextBlock(), TextBlock.TextProperty, new ShortcutKeyExtension("app.settings"));
        var chip = Bound(new Border { Child = text }, Visual.IsVisibleProperty, new ShortcutHasExtension("app.settings"));
        var window = new Window { Content = chip };
        window.Show();
        Settle();
        Assert.True(chip.IsVisible);
        Assert.Equal(KeyLabels.Show("Ctrl+,"), text.Text);

        Rebind(KeyBindingService.Current, "app.settings");
        Settle();

        Assert.False(chip.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ABoundKeyCap_IsNotHeldByTheService_OnceDetached()
    {
        // The service lives as long as the settings; a closed tab's key caps must not live with it.
        var window = new Window();
        window.Show();
        var cap = ShowBoundCap(window);
        window.Content = null;
        Settle();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(cap.IsAlive);
        window.Close();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ShowBoundCap(Window window)
    {
        var text = Bound(new TextBlock(), TextBlock.TextProperty, new ShortcutKeyExtension("file.new-script"));
        window.Content = text;
        Settle();
        Assert.Equal("Ctrl+N", text.Text);
        return new WeakReference(text);
    }

    // The views that show rebindable keys. Others name only fixed keys (the Claude panel's and the SQL preview's Ctrl+Enter, zooms).
    private static readonly string[] BoundViews = ["MainWindow.axaml", "ScriptTabView.axaml", "TableTabView.axaml", "GroupSwitcher.axaml"];

    private static string ViewText(string file) => File.ReadAllText(Path.Combine(RepoRoot(), "src", "DbExplorer.App", "Views", file));

    [Fact]
    public void EveryBoundId_ExistsInTheCatalogue()
    {
        var ids = BoundViews
            .SelectMany(f => Regex.Matches(ViewText(f), @"\{views:Shortcut(?:Gesture|Text|Key|Has)\s+(?:'[^']*'\s*,\s*)?([^\s,}]+)\s*\}"))
            .Select(m => m.Groups[1].Value)
            .ToList();
        var uses = BoundViews.Sum(f => Regex.Matches(ViewText(f), @"\{views:Shortcut(?:Gesture|Text|Key|Has)\b").Count);

        Assert.Equal(uses, ids.Count);   // a use the pattern cannot read (an unquoted text) would escape the check
        Assert.True(ids.Count >= 40, $"only {ids.Count} bound shortcuts found");
        Assert.All(ids, id => Assert.True(ShortcutCatalogue.Find(id) is { Rebindable: true }, $"{id} is not a rebindable command"));
    }

    [Fact]
    public void NoRebindableDefault_RemainsALiteralInTheViews()
    {
        var rebindable = ShortcutCatalogue.Rebindable.SelectMany(c => c.Defaults).Select(GestureKeys.UsText).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var file in BoundViews)
        {
            var lines = ViewText(file).Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                // F5 also refreshes the navigator's schema: a fixed key, written as a literal next to the word "Refresh".
                var fixedRefresh = lines[i].Contains("Refresh", StringComparison.Ordinal) || (i > 0 && lines[i - 1].Contains("Refresh", StringComparison.Ordinal));

                foreach (Match m in Regex.Matches(lines[i], "InputGesture=\"([^\"{]+)\""))
                {
                    var shown = KeyLabels.UsText(KeyGesture.Parse(m.Groups[1].Value));
                    if (rebindable.Contains(shown) && !(fixedRefresh && shown == "F5")) problems.Add($"{file}:{i + 1}: InputGesture {m.Groups[1].Value}");
                }
                foreach (Match m in Regex.Matches(lines[i], "\\bText=\"([^\"{]+)\""))
                    if (rebindable.Contains(m.Groups[1].Value) && !(fixedRefresh && m.Groups[1].Value == "F5")) problems.Add($"{file}:{i + 1}: Text {m.Groups[1].Value}");
                foreach (Match m in Regex.Matches(lines[i], "ToolTip\\.Tip=\"[^\"{]*\\(([^\")]+)\\)\""))
                    foreach (var key in Regex.Split(m.Groups[1].Value, " or | and "))
                        if (rebindable.Contains(key)) problems.Add($"{file}:{i + 1}: tooltip key {key}");

                // A key written inside a sentence goes stale after a rebind just as a key cap does: whole words, in any text or tip.
                foreach (Match m in Regex.Matches(lines[i], "\\b(?:Text|ToolTip\\.Tip)=\"([^\"{]*)\""))
                    foreach (var key in rebindable)
                        if (Regex.IsMatch(m.Groups[1].Value, $@"(?<![\w+]){Regex.Escape(key)}(?![\w+])") && !(fixedRefresh && key == "F5"))
                            problems.Add($"{file}:{i + 1}: {key} inside \"{m.Groups[1].Value}\"");
            }
        }

        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EveryGlobalAndTableTabRebindableId_HasACaseInMainShortcuts()
    {
        // MainShortcuts.Handle ends in `default: return false`: a command added to the catalogue without a case would resolve and
        // then do nothing. Most cases are guarded (overlay, active tab), so the source is checked rather than a run.
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DbExplorer.App", "Views", "MainShortcuts.cs"));
        var missing = ShortcutCatalogue.Rebindable
            .Where(c => c.Scope is ShortcutScope.Global or ShortcutScope.TableTab)
            .Where(c => !source.Contains($"case \"{c.Id}\"", StringComparison.Ordinal))
            .Select(c => c.Id)
            .ToList();

        Assert.Empty(missing);
    }

    // ---- the editor keys ----

    [Fact]
    public void EveryScriptEditorRebindableId_IsHandledByScriptTabKeys()
    {
        // A command added to the catalogue without a ScriptTabKeys mapping would resolve to None: its key would do nothing.
        var bindings = NewService();
        var unhandled = new List<string>();
        foreach (var command in ShortcutCatalogue.Rebindable.Where(c => c.Scope == ShortcutScope.ScriptEditor))
            foreach (var gesture in command.Defaults)
            {
                Assert.True(GestureKeys.TryToAvalonia(gesture, out var key, out var mods), $"{command.Id}: {gesture}");
                var handled = ScriptTabKeys.Resolve(bindings, key, mods) != ScriptKeyAction.None
                    || ScriptTabKeys.ResultTabIndex(bindings, key, mods) is not null;
                if (!handled) unhandled.Add($"{command.Id}: {gesture}");
            }

        Assert.Empty(unhandled);
    }
}
