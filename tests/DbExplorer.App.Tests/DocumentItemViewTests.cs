using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>The typed item viewer beside the document grid: labels, lazy children, long values, numbers, selection.</summary>
public sealed class DocumentItemViewTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;

    public DocumentItemViewTests()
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

    private static KeyValuePair<string, DocumentValue> A(string name, DocumentValue value) => new(name, value);

    private static DocumentItem Item(params KeyValuePair<string, DocumentValue>[] attributes) => new(attributes);

    private static ItemNodeViewModel Node(IEnumerable<ItemNodeViewModel> nodes, string name) => nodes.Single(n => n.Name == name);

    private DocumentTabViewModel Tab() =>
        new(_conn, "orders", new DocumentTabHooks((c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), _fx.Dialogs, _fx.Status));

    private void TwoItems()
    {
        _client.Descriptions["orders"] = new TableDescription("orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [],
            "PAY_PER_REQUEST", null, null, 2, 100, null, null, "ACTIVE");
        _client.Pages[""] = new DocumentPage(
        [
            Item(A("pk", new DocString("a")), A("name", new DocString("Ada"))),
            Item(A("pk", new DocString("b")), A("total", new DocNumber("12.50"))),
        ], null, 2, null);
    }

    [Fact]
    public void Viewer_ShowsTypeLabelsPerValue()
    {
        var item = Item(
            A("pk", new DocString("a")),
            A("profile", new DocMap(
            [
                A("name", new DocString("Ada")),
                A("age", new DocNumber("36")),
                A("vip", new DocBool(true)),
                A("phone", new DocNull()),
                A("tags", new DocList([new DocString("x"), new DocNumber("2")])),
                A("codes", new DocStringSet(["b", "c"])),
                A("scores", new DocNumberSet(["1", "2.5"])),
                A("avatar", new DocBinary([1, 2, 3])),
            ])));

        var viewer = new DocumentItemViewModel(item);

        Assert.Equal(["pk", "profile"], viewer.Roots.Select(n => n.Name));
        var profile = Node(viewer.Roots, "profile");
        Assert.Equal("M", profile.TypeLabel);
        Assert.Equal("{8 fields}", profile.Text);
        Assert.True(profile.IsExpandable);
        string Row(string name)
        {
            var n = Node(profile.Children, name);
            return $"{n.Name} ({n.TypeLabel}) {n.Text}";
        }
        Assert.Equal("name (S) Ada", Row("name"));
        Assert.Equal("age (N) 36", Row("age"));
        Assert.Equal("vip (BOOL) true", Row("vip"));
        Assert.Equal("phone (NULL) NULL", Row("phone"));
        Assert.Equal("tags (L) [2]", Row("tags"));
        Assert.Equal("codes (SS) {b, c}", Row("codes"));
        Assert.Equal("scores (NS) {1, 2.5}", Row("scores"));
        Assert.Equal("avatar (B) AQID", Row("avatar"));   // base64, as the JSON copy writes it
        var tags = Node(profile.Children, "tags");
        Assert.Equal(["[0] (S) x", "[1] (N) 2"], tags.Children.Select(n => $"{n.Name} ({n.TypeLabel}) {n.Text}"));
        Assert.Equal(["[0] (S) b", "[1] (S) c"], Node(profile.Children, "codes").Children.Select(n => $"{n.Name} ({n.TypeLabel}) {n.Text}"));
        Assert.False(Node(profile.Children, "name").IsExpandable);
        Assert.Empty(Node(profile.Children, "name").Children);
    }

    [Fact]
    public void Viewer_BuildsChildrenLazily()
    {
        DocumentValue deep = new DocString("bottom");
        for (var i = 0; i < 20; i++) deep = new DocMap([A($"level{20 - i}", deep)]);
        var big = new DocList(Enumerable.Range(0, 5_000).Select(i => (DocumentValue)new DocNumber(i.ToString())).ToList());
        var item = Item(A("pk", new DocString("a")), A("deep", deep), A("big", big));

        var viewer = new DocumentItemViewModel(item);

        Assert.Equal(3, viewer.NodesCreated);   // the roots only
        var deepNode = Node(viewer.Roots, "deep");
        Assert.Equal("{1 field}", deepNode.Text);
        Assert.Equal("[5000]", Node(viewer.Roots, "big").Text);
        Assert.Equal(3, viewer.NodesCreated);   // a summary does not walk into the value

        var level1 = deepNode.Children.Single();
        Assert.Equal(4, viewer.NodesCreated);   // one level
        Assert.Equal("level1", level1.Name);
        _ = deepNode.Children;
        Assert.Equal(4, viewer.NodesCreated);   // built once

        Assert.Equal(5_000, Node(viewer.Roots, "big").Children.Count);
        Assert.Equal(5_004, viewer.NodesCreated);
    }

    [Fact]
    public void Viewer_ExpandingANode_ShowsItsChildren()
    {
        var viewer = new DocumentItemViewModel(Item(A("address", new DocMap([A("city", new DocString("Paris"))]))));
        var address = viewer.Roots.Single();
        Assert.Equal(1, viewer.NodesCreated);
        Assert.DoesNotContain(address.ShownChildren, n => n.Name == "city");   // collapsed: a placeholder keeps the expander

        address.IsExpanded = true;

        Assert.Equal(["city"], address.ShownChildren.Select(n => n.Name));
    }

    [Fact]
    public void Viewer_LongString_IsCutForDisplay_AndCopiedWhole()
    {
        var exact = new string('a', 4_000);
        var longer = new string('b', 4_500);
        var viewer = new DocumentItemViewModel(Item(A("exact", new DocString(exact)), A("long", new DocString(longer))));

        var shown = Node(viewer.Roots, "exact");
        Assert.Equal(exact, shown.Text);
        Assert.False(shown.IsTruncated);

        var cut = Node(viewer.Roots, "long");
        Assert.True(cut.IsTruncated);
        Assert.Equal(4_000, cut.Text.Length);
        Assert.EndsWith("…", cut.Text);
        Assert.Equal(longer, cut.CopyText());
        Assert.Equal("\"" + longer + "\"", cut.CopyJson());
    }

    [Fact]
    public void Viewer_CopyJson_KeepsNumbersAsWritten()
    {
        const string big = "12345678901234567890123456789012345678";
        var viewer = new DocumentItemViewModel(Item(
            A("big", new DocNumber(big)),
            A("huge", new DocNumber("1E+125")),
            A("nested", new DocMap([A("n", new DocNumber(big))]))));

        Assert.Equal(big, Node(viewer.Roots, "big").Text);
        Assert.Equal(big, Node(viewer.Roots, "big").CopyJson());
        Assert.Equal("1E+125", Node(viewer.Roots, "huge").CopyJson());
        Assert.Contains("\"n\": " + big, Node(viewer.Roots, "nested").CopyJson());
        var json = viewer.ToJson();
        Assert.Contains("\"big\": " + big, json);
        Assert.Contains("\"huge\": 1E+125", json);
        Assert.Equal(DocumentValueFormat.ItemToJson(Item(
            A("big", new DocNumber(big)), A("huge", new DocNumber("1E+125")), A("nested", new DocMap([A("n", new DocNumber(big))]))), indented: true), json);
    }

    [Fact]
    public void Viewer_EmptyStringAndEmptySet_AreShownAsEmpty_NotAsMissing()
    {
        var viewer = new DocumentItemViewModel(Item(A("note", new DocString("")), A("codes", new DocStringSet([])), A("tags", new DocList([]))));

        Assert.Equal(["note", "codes", "tags"], viewer.Roots.Select(n => n.Name));
        var note = Node(viewer.Roots, "note");
        Assert.Equal("S", note.TypeLabel);
        Assert.Equal("", note.Text);
        Assert.True(note.IsEmptyValue);
        Assert.Equal("\"\"", note.CopyJson());
        var codes = Node(viewer.Roots, "codes");
        Assert.Equal("SS", codes.TypeLabel);
        Assert.Equal("{}", codes.Text);
        Assert.True(codes.IsEmptyValue);
        Assert.False(codes.IsExpandable);
        Assert.Equal("[]", codes.CopyJson());
        Assert.Equal("[0]", Node(viewer.Roots, "tags").Text);
        Assert.False(Node(viewer.Roots, "tags").IsExpandable);
    }

    [Fact]
    public async Task Viewer_FollowsTheSelectedRow()
    {
        TwoItems();
        var tab = Tab();
        await tab.ApplyAsync();
        Assert.Null(tab.SelectedItem);

        tab.SelectedRowIndex = 1;
        Assert.True(tab.CanShowItem);
        Assert.Equal(["pk", "total"], tab.SelectedItem!.Roots.Select(n => n.Name));
        Assert.Equal("12.50", Node(tab.SelectedItem.Roots, "total").Text);

        tab.SelectedRowIndex = 0;
        Assert.Equal("Ada", Node(tab.SelectedItem!.Roots, "name").Text);

        await tab.RefreshAsync();   // a new page: the old selection means nothing on it
        Assert.Equal(-1, tab.SelectedRowIndex);
        Assert.Null(tab.SelectedItem);
    }

    [Fact]
    public async Task Viewer_NoSelection_SaysSo()
    {
        TwoItems();
        var tab = Tab();
        await tab.ApplyAsync();
        tab.ShowItemViewer = true;

        Assert.False(tab.CanShowItem);
        Assert.Null(tab.SelectedItem);
        Assert.Equal("Select an item to read its attributes.", tab.ItemViewerHint);

        tab.SelectedRowIndex = 0;
        Assert.Null(tab.ItemViewerHint);
        tab.SelectedRowIndex = 7;   // out of the page
        Assert.Null(tab.SelectedItem);
        Assert.Equal(DocumentTabViewModel.NoItemSelectedText, tab.ItemViewerHint);
    }

    private static async Task Pump(int rounds = 20)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    [AvaloniaFact]
    public async Task Panel_EmptySet_ShowsEmpty_WithoutTheBraces()
    {
        _client.Descriptions["orders"] = new TableDescription("orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [],
            "PAY_PER_REQUEST", null, null, 1, 100, null, null, "ACTIVE");
        _client.Pages[""] = new DocumentPage(
            [Item(A("pk", new DocString("a")), A("codes", new DocStringSet([])), A("note", new DocString("")))], null, 1, null);
        var tab = Tab();
        var view = new DocumentTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1200, Height = 700 };
        window.Show();
        await tab.RefreshAsync();
        tab.ShowItemViewer = true;
        tab.SelectedRowIndex = 0;
        await Pump();

        var tree = view.GetVisualDescendants().OfType<TreeView>().Single(t => t.Name == "ItemTree");
        var rows = tree.GetVisualDescendants().OfType<TreeViewItem>().ToList();
        foreach (var name in new[] { "codes", "note" })
        {
            var row = rows.Single(r => r.DataContext is ItemNodeViewModel n && n.Name == name && r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == name));
            var texts = row.GetVisualDescendants().OfType<TextBlock>().ToList();
            Assert.True(texts.Single(t => t.Name == "EmptyText").IsEffectivelyVisible);
            Assert.False(texts.Single(t => t.Name == "ValueText").IsEffectivelyVisible);   // "{}" would print under "empty"
        }
        Assert.True(rows.Single(r => r.DataContext is ItemNodeViewModel { Name: "pk" }).GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Name == "ValueText").IsEffectivelyVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Panel_ToggleShowsAndHides()
    {
        TwoItems();
        var tab = Tab();
        var view = new DocumentTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1200, Height = 700 };
        window.Show();
        await tab.RefreshAsync();
        await Pump();

        var toggle = view.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "ItemViewerToggle");
        Assert.Equal("Show the selected item", ToolTip.GetTip(toggle));
        Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(toggle)));
        var panel = view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "ItemPanel");
        Assert.False(panel.IsVisible);

        toggle.IsChecked = true;
        await Pump(4);
        Assert.True(tab.ShowItemViewer);
        Assert.True(panel.IsVisible);
        Assert.True(panel.Bounds.Width > 100);
        var hint = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "ItemViewerHint");
        Assert.True(hint.IsEffectivelyVisible);
        Assert.Equal(DocumentTabViewModel.NoItemSelectedText, hint.Text);

        // picking a row in the grid fills the panel
        var grid = view.GetVisualDescendants().OfType<ResultGrid>().Single(g => g.Name == "ItemsGrid");
        grid.SelectRow(1);
        await Pump(4);
        Assert.Equal(1, tab.SelectedRowIndex);
        Assert.False(hint.IsEffectivelyVisible);
        var tree = view.GetVisualDescendants().OfType<TreeView>().Single(t => t.Name == "ItemTree");
        Assert.Contains(tree.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "12.50");

        toggle.IsChecked = false;
        await Pump(4);
        Assert.False(tab.ShowItemViewer);
        Assert.False(panel.IsVisible);
        window.Close();
    }
}
