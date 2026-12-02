using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

/// <summary>The text filter of the Structure sub-tab: what matches, the counts, the hidden sections, the empty state.</summary>
public class StructureFilterTests : IDisposable
{
    private readonly TableTabFixture _t = new();
    public void Dispose() => _t.Dispose();

    // id (PK, NOT NULL), customer_id (FK, NULL), email (NOT NULL), total (NULL), remark (NULL); one FK; a unique and a plain index.
    private static TableInfo Invoices() => new(
        new TableRef(null, "invoices"), false,
        [
            new ColumnInfo("id", "INTEGER", typeof(long), false, true, 0),
            new ColumnInfo("customer_id", "INTEGER", typeof(long), true, false, 1),
            new ColumnInfo("email", "TEXT", typeof(string), false, false, 2),
            new ColumnInfo("total", "REAL", typeof(double), true, false, 3),
            new ColumnInfo("remark", "TEXT", typeof(string), true, false, 4),
        ],
        [new ForeignKeyInfo("fk_invoices_customer", ["customer_id"], new TableRef(null, "customers"), ["id"])],
        [new IndexInfo("ix_invoices_email", true, ["email"]), new IndexInfo("ix_invoices_customer", false, ["customer_id"])]);

    private static StructureViewModel Build(List<string>? jumped = null, List<TableRef>? opened = null) =>
        new(Invoices(), t => { opened?.Add(t); return Task.CompletedTask; }, jumped is null ? null : jumped.Add);

    private static List<string> Names(StructureViewModel s) => s.Columns.Select(c => c.Name).ToList();

    [Fact]
    public void NoFilter_ShowsEverything_WithTheTitlesOfToday()
    {
        var s = Build();

        Assert.False(s.HasFilter);
        Assert.Equal(5, s.Columns.Count);
        Assert.Equal("COLUMNS (5)", s.ColumnsTitle);
        Assert.Equal("FOREIGN KEYS (1)", s.ForeignKeysTitle);
        Assert.Equal("INDEXES (2)", s.IndexesTitle);
        Assert.True(s.ShowColumns && s.ShowForeignKeys && s.ShowIndexes);
        Assert.False(s.NoMatch);
    }

    [Fact]
    public void ATableWithoutKeysOrIndexes_StillShowsItsEmptySections_WhenNotFiltering()
    {
        var s = new StructureViewModel(
            new TableInfo(new TableRef(null, "t"), false, [new ColumnInfo("a", "INTEGER", typeof(long), true, false, 0)], [], []),
            _ => Task.CompletedTask);

        Assert.True(s.ShowForeignKeys);
        Assert.True(s.ShowIndexes);
        Assert.False(s.HasForeignKeys);
        Assert.False(s.NoMatch);
    }

    [Fact]
    public void ANameFilter_KeepsTheMatchingRows_AndCountsThem()
    {
        var s = Build();

        s.FilterText = "email";

        Assert.Equal(["email"], Names(s));
        Assert.Equal("COLUMNS (1 of 5)", s.ColumnsTitle);
        Assert.False(s.ShowForeignKeys);
        Assert.Equal(["ix_invoices_email"], s.Indexes.Select(i => i.Name));
        Assert.Equal("INDEXES (1 of 2)", s.IndexesTitle);
        Assert.True(s.HasFilter);
        Assert.False(s.NoMatch);
    }

    [Fact]
    public void Matching_IsCaseInsensitive_AndTheQueryIsTrimmed()
    {
        var s = Build();

        s.FilterText = "  EMAIL  ";

        Assert.Equal(["email"], Names(s));
    }

    [Fact]
    public void ABlankQuery_IsNoFilter()
    {
        var s = Build();
        s.FilterText = "email";

        s.FilterText = "   ";

        Assert.False(s.HasFilter);
        Assert.Equal(5, s.Columns.Count);
        Assert.Equal("COLUMNS (5)", s.ColumnsTitle);
    }

    [Fact]
    public void SeveralWords_MustAllMatchTheSameRow()
    {
        var s = Build();

        s.FilterText = "customer integer";   // name of one column, type of the same column; "id" is INTEGER too but not a customer

        Assert.Equal(["customer_id"], Names(s));
        Assert.False(s.ShowForeignKeys);   // no foreign key says "integer"
        Assert.False(s.ShowIndexes);

        s.FilterText = "integer text";   // two words that never meet in one row

        Assert.True(s.NoMatch);
    }

    [Theory]
    [InlineData("TEXT", new[] { "email", "remark" })]                            // data type
    [InlineData("pk", new[] { "id" })]                                         // key text
    [InlineData("fk", new[] { "customer_id" })]
    [InlineData("customers (id)", new[] { "customer_id" })]                    // references, as shown
    [InlineData("not null", new[] { "id", "email" })]                          // nullability, both words on the same row
    public void AColumn_MatchesItsVisibleText(string query, string[] expected)
    {
        var s = Build();

        s.FilterText = query;

        Assert.Equal(expected, Names(s));
    }

    [Fact]
    public void AForeignKey_MatchesItsNameColumnsAndTarget()
    {
        var s = Build();

        foreach (var query in new[] { "fk_invoices", "customer_id", "customers" })
        {
            s.FilterText = query;
            Assert.Equal(["fk_invoices_customer"], s.ForeignKeys.Select(f => f.Name));
        }
        Assert.Equal("FOREIGN KEYS (1 of 1)", s.ForeignKeysTitle);
    }

    [Fact]
    public void AnIndex_MatchesItsNameColumnsAndTheWordUnique()
    {
        var s = Build();

        s.FilterText = "unique";
        Assert.Equal(["ix_invoices_email"], s.Indexes.Select(i => i.Name));

        s.FilterText = "ix_invoices";
        Assert.Equal(2, s.Indexes.Count);
    }

    [Fact]
    public void ASectionWithoutMatch_IsHidden_AndTheOthersStay()
    {
        var s = Build();

        s.FilterText = "total";

        Assert.Equal(["total"], Names(s));
        Assert.True(s.ShowColumns);
        Assert.False(s.ShowForeignKeys);
        Assert.False(s.ShowIndexes);
        Assert.False(s.NoMatch);
    }

    [Fact]
    public void NothingMatches_IsTheNoMatchState()
    {
        var s = Build();

        s.FilterText = "zzz";

        Assert.True(s.NoMatch);
        Assert.False(s.ShowColumns || s.ShowForeignKeys || s.ShowIndexes);
        Assert.Empty(s.Columns);
    }

    [Fact]
    public void ClearFilter_RestoresEverything_AndIsOnlyAvailableWhileFiltering()
    {
        var s = Build();
        Assert.False(s.ClearFilterCommand.CanExecute(null));

        s.FilterText = "zzz";
        Assert.True(s.ClearFilterCommand.CanExecute(null));
        s.ClearFilterCommand.Execute(null);

        Assert.Equal("", s.FilterText);
        Assert.False(s.HasFilter);
        Assert.False(s.NoMatch);
        Assert.Equal(5, s.Columns.Count);
        Assert.False(s.ClearFilterCommand.CanExecute(null));
    }

    [Fact]
    public void ChangingTheFilter_RaisesWhatTheViewBinds()
    {
        var s = Build();
        var changed = new List<string?>();
        s.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        s.FilterText = "email";

        Assert.Contains(nameof(StructureViewModel.Columns), changed);
        Assert.Contains(nameof(StructureViewModel.ColumnsTitle), changed);
        Assert.Contains(nameof(StructureViewModel.ShowForeignKeys), changed);
        Assert.Contains(nameof(StructureViewModel.NoMatch), changed);
        Assert.Contains(nameof(StructureViewModel.HasFilter), changed);
    }

    [Fact]
    public async Task FilteredRows_KeepTheirCommands()
    {
        var jumped = new List<string>();
        var opened = new List<TableRef>();
        var s = Build(jumped, opened);

        s.FilterText = "customer";
        s.Columns.Single().Jump();
        await s.Columns.Single().OpenReferenceAsync();
        await s.ForeignKeys.Single().OpenAsync();

        Assert.Equal(["customer_id"], jumped);
        Assert.Equal(2, opened.Count);
    }

    [Fact]
    public void TheEmptyStructure_IsNotShared_SoAFilterTypedInOneTabStaysThere()
    {
        var a = StructureViewModel.Empty;
        a.FilterText = "x";

        Assert.False(StructureViewModel.Empty.HasFilter);
    }

    [Fact]
    public async Task ARebuiltStructure_KeepsTheTypedFilter()
    {
        var tab = await _t.OpenTab("customers");
        tab.Structure.FilterText = "boss";
        Assert.Equal(["boss_id"], tab.Structure.Columns.Select(c => c.Name));

        await tab.ReloadAsync();

        Assert.Equal("boss", tab.Structure.FilterText);
        Assert.Equal(["boss_id"], tab.Structure.Columns.Select(c => c.Name));
    }
}

/// <summary>The filter box of the Structure sub-tab, in a real (headless) table view.</summary>
public class StructureFilterViewTests : IDisposable
{
    private readonly TableTabFixture _t = new();
    public void Dispose() => _t.Dispose();

    private static async Task Pump(int rounds = 10)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    private async Task<(TableTabView View, Window Window, TabControl Tabs)> Show(int subTab)
    {
        var tab = await _t.OpenTab("customers");
        tab.FiltersVisible = false;   // they start shown: Ctrl+F on the Data tab must be seen to show them
        var view = new TableTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        window.Show();
        var tabs = view.FindControl<TabControl>("SubTabs")!;
        tabs.SelectedIndex = subTab;
        await Pump();
        tabs.ContainerFromIndex(subTab)!.Focus();   // a key press goes to the focused control: the view's handler needs one inside the view
        await Pump();
        return (view, window, tabs);
    }

    private static List<DataGrid> StructureGrids(TableTabView view) =>
        view.GetVisualDescendants().OfType<DataGrid>().Where(g => g.Classes.Contains("structure")).ToList();

    private static int RowCount(DataGrid grid) => ((System.Collections.ICollection)grid.ItemsSource!).Count;

    [AvaloniaFact]
    public async Task Typing_NarrowsTheGrids_AndEscClears()
    {
        var (view, window, _) = await Show(1);
        var box = view.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StructureFilterBox");
        var grids = StructureGrids(view);
        Assert.Equal(3, RowCount(grids[0]));
        Assert.All(grids, g => Assert.True(g.IsEffectivelyVisible));

        box.Focus();
        window.KeyTextInput("boss");
        await Pump();

        Assert.Equal("boss", ((TableTabViewModel)view.DataContext!).Structure.FilterText);
        grids = StructureGrids(view);
        Assert.Equal(["boss_id"], grids[0].ItemsSource!.Cast<StructureColumn>().Select(c => c.Name));
        Assert.True(grids[0].IsEffectivelyVisible);
        Assert.True(grids[1].IsEffectivelyVisible);   // the self foreign key matches
        Assert.False(grids[2].IsEffectivelyVisible);   // no index mentions "boss"

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Pump();

        Assert.Equal("", box.Text ?? "");
        Assert.Equal(3, RowCount(StructureGrids(view)[0]));
        window.Close();
    }

    [AvaloniaFact]
    public async Task NoMatch_ShowsTheEmptyState_WithAClearButton()
    {
        var (view, window, _) = await Show(1);
        var vm = ((TableTabViewModel)view.DataContext!).Structure;

        vm.FilterText = "zzz";
        await Pump();

        var empty = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("empty") && p.IsEffectivelyVisible);
        Assert.Contains(empty.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No match");
        Assert.All(StructureGrids(view), g => Assert.False(g.IsEffectivelyVisible));
        var clear = empty.GetVisualDescendants().OfType<Button>().Single();
        clear.Command!.Execute(null);
        Assert.Equal("", vm.FilterText);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlF_OnTheStructureTab_FocusesTheFilterBox_NotTheWhereRow()
    {
        var (view, window, _) = await Show(1);

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        await Pump();

        var box = view.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "StructureFilterBox");
        Assert.True(box.IsFocused);
        Assert.False(((TableTabViewModel)view.DataContext!).FiltersVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task CtrlF_OnTheDataTab_StillShowsTheWhereBox()
    {
        var (view, window, _) = await Show(0);

        window.KeyPressQwerty(PhysicalKey.F, RawInputModifiers.Control);
        await Pump();

        Assert.True(((TableTabViewModel)view.DataContext!).FiltersVisible);
        Assert.True(view.FindControl<TextBox>("WhereBox")!.IsFocused);
        window.Close();
    }
}
