using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>The document tab's view over a view model on the fake driver: key bar, grid, pager and cell menu.</summary>
public sealed class DocumentTabViewTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;

    public DocumentTabViewTests()
    {
        var driver = new FakeDocumentDriver { NewClient = () => _client };
        _fx = new TreeFixture(_ => driver);
        _conn = TreeFixture.Conn("Orders (AWS)", database: "eu-west-3", kind: DbKind.DynamoDb) with
        {
            Host = null,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev-sso"),
        };
    }

    public void Dispose() => _fx.Dispose();

    private static async Task Pump(int rounds = 20)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    private void Describe(string pkType = "S", bool sortKey = true, bool index = false)
    {
        List<KeyAttribute> keys = [new KeyAttribute("pk", pkType, KeyRole.Partition)];
        if (sortKey) keys.Add(new KeyAttribute("sk", "N", KeyRole.Sort));
        IReadOnlyList<IndexDescription> indexes = index
            ? [new IndexDescription("by-status", IndexKind.Global, [new KeyAttribute("status", "S", KeyRole.Partition)], "ALL", null, null)]
            : [];
        _client.Descriptions["orders"] = new TableDescription("orders", keys, indexes, "PAY_PER_REQUEST", null, null, 2, 100, null, null, "ACTIVE");
    }

    private static DocumentItem Item(params (string Name, DocumentValue Value)[] attributes) =>
        new(attributes.Select(a => new KeyValuePair<string, DocumentValue>(a.Name, a.Value)).ToList());

    private void TwoItems(string? next = null) => _client.Pages[""] = new DocumentPage(
    [
        Item(("pk", new DocString("a")), ("sk", new DocNumber("1")), ("name", new DocString("Ada"))),
        Item(("pk", new DocString("b")), ("sk", new DocNumber("2")), ("tags", new DocList([new DocString("x")]))),
    ], next is null ? null : new DocumentCursor([new KeyValuePair<string, DocumentValue>("pk", new DocString(next))]), 2, 0.5);

    private readonly ScriptedEditorDialogs _editors = new();

    private async Task<(DocumentTabViewModel Tab, DocumentTabView View, Window Window)> Show(
        DocumentQuerySpec? spec = null, bool read = true, bool editing = false, bool readOnly = false)
    {
        var conn = readOnly ? _conn with { ReadOnly = true } : _conn;
        var hooks = editing
            ? new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status,
                new DocumentWriteGate(new ProductionGuard(new FakeProductionDialogs())), id => _fx.Sessions.FindDocument(id), _ => true, _editors)
            : new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status);
        var tab = new DocumentTabViewModel(conn, "orders", hooks, spec);
        var view = new DocumentTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1200, Height = 700 };
        window.Show();
        if (read) await tab.RefreshAsync();   // F5: describes again, the session caches descriptions across tabs
        await Pump();
        return (tab, view, window);
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [AvaloniaFact]
    public async Task Grid_ShowsTheColumnsAndRows()
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show();

        var grid = Named<ResultGrid>(view, "ItemsGrid");
        Assert.Equal(["pk", "sk", "name", "tags"], grid.Columns!.Select(c => c.Name));
        Assert.Equal(4, grid.Grid.Columns.Count);
        Assert.Equal(2, grid.Grid.ItemsSource!.Cast<object>().Count());
        Assert.Equal("Page 1", Named<TextBlock>(view, "PageText").Text);
        Assert.Equal(tab.StatusText, Named<TextBlock>(view, "StatusText").Text);
        Assert.StartsWith("Scan · page 1 · 2 items", tab.StatusText);
        Assert.False(Named<StackPanel>(view, "NotLoadedState").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task IndexPicker_HiddenWithoutIndexes_ShownWithOne()
    {
        Describe(index: false);
        var (_, view, window) = await Show();
        Assert.False(Named<StackPanel>(view, "IndexField").IsVisible);
        window.Close();

        Describe(index: true);
        var (tab, view2, window2) = await Show();
        Assert.True(Named<StackPanel>(view2, "IndexField").IsVisible);
        var box = Named<ComboBox>(view2, "IndexBox");
        Assert.Equal(0, box.SelectedIndex);

        box.SelectedIndex = 1;   // by position: the index, never a text that could name the table
        await Pump(4);
        Assert.Equal("by-status", tab.IndexName);
        Assert.Equal("status", Named<TextBlock>(view2, "PartitionLabel").Text);
        Assert.False(Named<StackPanel>(view2, "SortField").IsVisible);   // the index has no sort key
        window2.Close();
    }

    [AvaloniaFact]
    public async Task SortFields_HiddenWithoutASortKey()
    {
        Describe(sortKey: false);
        var (_, view, window) = await Show();
        Assert.False(Named<StackPanel>(view, "SortField").IsVisible);
        Assert.Equal("pk", Named<TextBlock>(view, "PartitionLabel").Text);
        window.Close();

        Describe(sortKey: true);
        var (tab, view2, window2) = await Show();
        Assert.True(Named<StackPanel>(view2, "SortField").IsVisible);
        Assert.False(Named<TextBox>(view2, "SortBox").IsVisible);   // no operator chosen yet
        tab.SortOp = SortOp.Between;
        await Pump(4);
        Assert.True(Named<TextBox>(view2, "SortBox").IsVisible);
        Assert.True(Named<TextBox>(view2, "Sort2Box").IsVisible);
        window2.Close();
    }

    [AvaloniaFact]
    public async Task InvalidPartitionValue_ShowsTheFieldErrorUnderTheBox()
    {
        Describe(pkType: "N");
        var (tab, view, window) = await Show(read: false);
        tab.PartitionText = "abc";

        await tab.ApplyAsync();
        await Pump();

        var error = Named<TextBlock>(view, "PartitionError");
        Assert.True(error.IsVisible);
        Assert.Equal("\"abc\" is not a number (pk is a number key).", error.Text);
        Assert.Contains("error", Named<TextBox>(view, "PartitionBox").Classes);
        Assert.Empty(_client.Requests);   // nothing was sent
        window.Close();
    }

    [AvaloniaFact]
    public async Task Read_IsTheOnlyAccentButton()
    {
        Describe();
        TwoItems();
        var (_, view, window) = await Show();

        var accents = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("accent") || b.Classes.Contains("primary")).ToList();

        Assert.Equal("Read", Assert.Single(accents).Content);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Next_IsDisabledOnTheLastPage_AndItsTooltipSaysWhy()
    {
        Describe();
        TwoItems(next: "b");
        var (tab, view, window) = await Show();
        var next = Named<Button>(view, "NextButton");
        Assert.True(next.IsEffectivelyEnabled);

        await tab.NextPageAsync();   // the page after "b" is the last one (no cursor)
        await Pump();

        Assert.Equal("Page 2", Named<TextBlock>(view, "PageText").Text);
        Assert.False(next.IsEffectivelyEnabled);
        Assert.Equal(DocumentTabViewModel.LastPageTip, ToolTip.GetTip(next));
        Assert.True(ToolTip.GetShowOnDisabled(next));
        Assert.True(Named<Button>(view, "PreviousButton").IsEffectivelyEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Grid_HasNoFilterRow_NoSort_AndNoEdit()
    {
        Describe();
        TwoItems();
        var (_, view, window) = await Show();

        var grid = Named<ResultGrid>(view, "ItemsGrid");
        Assert.Null(grid.Features);
        Assert.Null(grid.Editing);
        Assert.Empty(grid.GetVisualDescendants().OfType<TextBox>());   // no filter boxes in the headers
        Assert.True(grid.Grid.IsReadOnly);
        window.Close();
    }

    [AvaloniaFact]
    public async Task NotLoaded_ShowsTheEmptyState_WithASecondaryReload()
    {
        Describe();
        var tab = new DocumentTabViewModel(_conn, "orders",
            new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status), restored: true);
        var view = new DocumentTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1200, Height = 700 };
        window.Show();
        await Pump();

        var state = Named<StackPanel>(view, "NotLoadedState");
        Assert.True(state.IsVisible);
        var reload = state.GetVisualDescendants().OfType<Button>().Single();
        Assert.DoesNotContain("accent", reload.Classes);
        Assert.Equal(DocumentTabViewModel.NotLoadedText, Named<TextBlock>(view, "StatusText").Text);
        Assert.Empty(_client.Requests);
        window.Close();
    }

    [AvaloniaFact]
    public async Task IconButtons_HaveATooltipAndAName()
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show();
        tab.AddFilterCommand.Execute(null);
        await Pump(4);

        var iconOnly = view.GetVisualDescendants().OfType<Button>().Where(b => b.Content is null).ToList();

        Assert.NotEmpty(iconOnly);
        Assert.All(iconOnly, b =>
        {
            Assert.NotNull(ToolTip.GetTip(b));
            Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b)));
        });
        Assert.Equal(DocumentTabViewModel.FilterTip, ToolTip.GetTip(Named<StackPanel>(view, "FiltersSection")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task CellMenu_CopiesTheItemAsJson_AndDimsSqlAndEdit()
    {
        Describe();
        TwoItems();
        var (_, view, window) = await Show();
        var grid = Named<ResultGrid>(view, "ItemsGrid");
        var cell = grid.GetVisualDescendants().OfType<GridCell>().First(c => c.Text == "Ada");

        var at = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        await Pump();

        var menu = grid.Grid.ContextMenu!;
        Assert.True(menu.IsOpen);
        var items = menu.Items.OfType<MenuItem>().ToList();
        var copyAs = items.Single(i => Equals(i.Header, "Copy as")).Items.OfType<MenuItem>().ToList();
        foreach (var sql in copyAs.Where(i => i.Header is string h && h.StartsWith("SQL", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.False(sql.IsEnabled);
            Assert.Equal("Not available for DynamoDB. Export as JSON or CSV.", ToolTip.GetTip(sql));
        }
        Assert.Equal(2, copyAs.Count(i => i.Header is string h && h.StartsWith("SQL", StringComparison.OrdinalIgnoreCase)));
        var edit = items.Single(i => Equals(i.Header, "Edit…"));
        Assert.True(edit.IsVisible);
        Assert.False(edit.IsEnabled);
        Assert.Equal(DocumentTabViewModel.ReadFirstText, ToolTip.GetTip(edit));   // no session known: nothing to write to
        Assert.DoesNotContain(items, i => Equals(i.Header, "Edit cell") && i.IsVisible);
        Assert.DoesNotContain(items, i => Equals(i.Header, "Delete row") && i.IsVisible);
        Assert.DoesNotContain(items, i => Equals(i.Header, "Add row") && i.IsVisible);

        copyAs.Single(i => Equals(i.Header, "JSON")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await Pump();
        var copied = await window.Clipboard!.TryGetTextAsync();
        Assert.Equal(DocumentValueFormat.ItemToJson(Item(("pk", new DocString("a")), ("sk", new DocNumber("1")), ("name", new DocString("Ada"))), indented: true), copied);
        menu.Close();
        window.Close();
    }

    private async Task<(ContextMenu Menu, List<MenuItem> Items, ResultGrid Grid, Window Window, DocumentTabViewModel Tab)> OpenCellMenu(
        bool editing, bool readOnly = false)
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show(editing: editing, readOnly: readOnly);
        var grid = Named<ResultGrid>(view, "ItemsGrid");
        var cell = grid.GetVisualDescendants().OfType<GridCell>().First(c => c.Text == "Ada");
        var at = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Right);
        window.MouseUp(at, MouseButton.Right);
        await Pump();
        var menu = grid.Grid.ContextMenu!;
        Assert.True(menu.IsOpen);
        return (menu, menu.Items.OfType<MenuItem>().ToList(), grid, window, tab);
    }

    [AvaloniaFact]
    public async Task CellMenu_ItemEntries_EnabledWhenAllowed_AndEditOpensTheEditorOnce()
    {
        var (menu, items, _, window, _) = await OpenCellMenu(editing: true);

        var edit = items.Single(i => Equals(i.Header, "Edit…"));
        var create = items.Single(i => Equals(i.Header, "New item"));
        var delete = items.Single(i => Equals(i.Header, "Delete item"));
        Assert.All(new[] { edit, create, delete }, i => { Assert.True(i.IsVisible); Assert.True(i.IsEnabled); });
        Assert.Contains("danger", delete.Classes);

        edit.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await Pump();
        Assert.Single(_editors.Opened);
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task CellMenu_ItemEntries_OnAReadOnlyConnection_AreVisibleAndSayWhy()
    {
        var (menu, items, _, window, _) = await OpenCellMenu(editing: true, readOnly: true);

        foreach (var header in new[] { "Edit…", "New item", "Delete item" })
        {
            var item = items.Single(i => Equals(i.Header, header));
            Assert.True(item.IsVisible);
            Assert.False(item.IsEnabled);
            Assert.Equal(DocumentWriteGate.ReadOnlyText, ToolTip.GetTip(item));
        }
        Assert.Empty(_editors.Opened);
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task ToolbarItemButtons_HaveNameAndTooltip_AndSayWhyWhenOff()
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show(editing: true);

        var create = Named<Button>(view, "NewItemButton");
        var edit = Named<Button>(view, "EditItemButton");
        var delete = Named<Button>(view, "DeleteItemButton");
        Assert.Equal(["New item", "Edit item", "Delete item"], new[] { create, edit, delete }.Select(b => AutomationProperties.GetName(b)));
        Assert.True(create.IsEnabled);
        Assert.Equal("New item", ToolTip.GetTip(create));
        Assert.False(edit.IsEnabled);
        Assert.Equal(DocumentTabViewModel.SelectOneText, ToolTip.GetTip(edit));
        Assert.False(delete.IsEnabled);
        Assert.Equal(DocumentTabViewModel.SelectOneText, ToolTip.GetTip(delete));

        tab.SelectedRowIndex = 0;
        await Pump(4);
        Assert.True(edit.IsEnabled);
        Assert.Equal("Edit item", ToolTip.GetTip(edit));
        Assert.True(delete.IsEnabled);
        Assert.Equal("Delete item", ToolTip.GetTip(delete));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ToolbarItemButtons_OnAReadOnlyConnection_AreAllDimmedWithTheReason()
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show(editing: true, readOnly: true);
        tab.SelectedRowIndex = 0;
        await Pump(4);

        foreach (var name in new[] { "NewItemButton", "EditItemButton", "DeleteItemButton" })
        {
            var b = Named<Button>(view, name);
            Assert.False(b.IsEnabled);
            Assert.Equal(DocumentWriteGate.ReadOnlyText, ToolTip.GetTip(b));
        }
        window.Close();
    }

    [AvaloniaFact]
    public async Task CellMenu_OnASelectedColumn_OffersToUnselectIt()
    {
        Describe();
        TwoItems();
        var (_, view, window) = await Show();
        var grid = Named<ResultGrid>(view, "ItemsGrid");
        var cell = grid.GetVisualDescendants().OfType<GridCell>().First(c => c.Text == "Ada");
        var at = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Right);   // the menu's cell
        window.MouseUp(at, MouseButton.Right);
        await Pump();
        var menu = grid.Grid.ContextMenu!;
        Assert.True(menu.IsOpen);
        Assert.Contains(menu.Items.OfType<MenuItem>(), i => Equals(i.Header, "Select column"));
        menu.Close();
        await Pump(4);

        grid.ToggleColumnSelection(cell.Index);
        await Pump(4);
        // A right press on the selection is handled (it keeps the selection), so the headless platform raises no
        // context request after it: raise it on the same cell, as the platform does.
        cell.RaiseEvent(new ContextRequestedEventArgs());
        await Pump();

        Assert.True(menu.IsOpen);
        Assert.Contains(menu.Items.OfType<MenuItem>(), i => Equals(i.Header, "Unselect column"));
        menu.Close();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Enter_InEveryFilterBox_Reads()
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show();
        tab.AddFilterCommand.Execute(null);
        await Pump(4);

        var boxes = Named<ItemsControl>(view, "FilterRows").GetVisualDescendants().OfType<TextBox>()
            .Where(b => AutomationProperties.GetName(b) is not null).ToList();   // not the combo boxes' inner boxes

        Assert.Equal(["Filter attribute", "Filter value"], boxes.Select(AutomationProperties.GetName));
        Assert.All(boxes, box => Assert.Contains(box.KeyBindings,
            k => k.Gesture == new KeyGesture(Key.Enter) && ReferenceEquals(k.Command, tab.ReadCommand)));
        window.Close();
    }

    [AvaloniaFact]
    public async Task StructureSample_ButtonReadsOnce_AndShowsTheAttributesWithoutTouchingTheGrid()
    {
        Describe();
        TwoItems();
        var (tab, view, window) = await Show();
        Named<TabControl>(view, "SubTabs").SelectedIndex = 1;
        await Pump();

        var button = Named<Button>(view, "StructureSampleButton");
        Assert.Equal("Sample 50 items", AutomationProperties.GetName(button));
        Assert.Equal(DocumentStructureViewModel.SampleTooltip, ToolTip.GetTip(button));
        var columns = tab.GridColumns.Select(c => c.Name).ToList();
        int Reads() { lock (_client.Requests) return _client.Requests.Count; }
        var before = Reads();

        await tab.Structure.TakeSampleCommand.ExecuteAsync(null);
        await Pump();

        Assert.Equal(before + 1, Reads());
        Assert.Equal(columns, tab.GridColumns.Select(c => c.Name));   // the sample never adds grid columns
        Assert.Contains(tab.Structure.Sections, s => s.Title == "Attributes seen in the first 2 items read");
        window.Close();
    }
}
