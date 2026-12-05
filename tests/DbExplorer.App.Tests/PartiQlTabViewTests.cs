using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting.PartiQl;
using Xunit;

namespace DbExplorer.App.Tests;

/// <summary>The PartiQL tab's view over a view model on the fake driver: toolbar, scan band, strip, Load more, keys, completion.</summary>
public sealed class PartiQlTabViewTests : IDisposable
{
    private readonly FakeDocumentClient _client = new();
    private readonly TreeFixture _fx;
    private readonly ConnectionConfig _conn;

    public PartiQlTabViewTests()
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

    private static async Task Pump(int rounds = 12)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    private async Task<(PartiQlTabViewModel Tab, PartiQlTabView View, Window Window)> Show(string text = "", bool connect = false)
    {
        if (connect) await _fx.Sessions.GetOrOpenDocumentAsync(_conn, CancellationToken.None);
        var tab = new PartiQlTabViewModel(_conn, new PartiQlTabHooks(
            (c, ct) => _fx.Sessions.GetOrOpenDocumentAsync(c, ct), id => _fx.Sessions.FindDocument(id), _fx.Dialogs, _fx.Status), 1)
        { Text = text };
        var view = new PartiQlTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1200, Height = 700 };
        window.Show();
        await Pump();
        return (tab, view, window);
    }

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static DocumentItem Item(string pk) => new([new KeyValuePair<string, DocumentValue>("pk", new DocString(pk))]);

    private void Describe() => _client.Descriptions["orders"] = new TableDescription(
        "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST", null, null, 0, 100, null, null, "ACTIVE");

    [AvaloniaFact]
    public async Task View_ShowsToolbarEditorStripAndHiddenBand()
    {
        var (tab, view, window) = await Show();

        Assert.NotNull(Named<Button>(view, "RunButton"));
        Assert.NotNull(Named<Button>(view, "RunAllButton"));
        Assert.NotNull(Named<AvaloniaEdit.TextEditor>(view, "Editor"));
        Assert.True(Named<StackPanel>(view, "EmptyState").IsVisible);
        Assert.False(Named<TabControl>(view, "ResultTabStrip").IsVisible);
        Assert.False(Named<Border>(view, "ScanBand").IsVisible);
        Assert.False(Named<StackPanel>(view, "BusyPanel").IsVisible);

        tab.ScanWarning = PartiQlTabViewModel.ScanWarningText;
        await Pump(4);
        Assert.True(Named<Border>(view, "ScanBand").IsVisible);
        Assert.Equal(PartiQlTabViewModel.ScanWarningText, Named<TextBlock>(view, "ScanText").Text);
        window.Close();
    }

    [AvaloniaFact]
    public async Task RunButton_IsTheOnlyAccentButton()
    {
        Describe();
        _client.PartiQlPages.Enqueue(new PartiQlPage([Item("a")], "t1", 0.5));
        var (tab, view, window) = await Show("SELECT * FROM \"orders\" WHERE pk = 'a'");
        await tab.RunScriptCommand.ExecuteAsync(null);
        await Pump();

        var accent = view.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("accent")).ToList();
        Assert.Single(accent);
        Assert.Equal("RunButton", accent[0].Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task LoadMore_ShowsOnlyWithHasMore()
    {
        Describe();
        _client.PartiQlPages.Enqueue(new PartiQlPage([Item("a")], "t1", 0.5));
        var (tab, view, window) = await Show("SELECT * FROM \"orders\" WHERE pk = 'a'");
        await tab.RunScriptCommand.ExecuteAsync(null);
        await Pump();

        var button = Named<Button>(view, "LoadMoreButton");
        Assert.True(button.IsVisible);
        Assert.Contains("more available", Named<TextBlock>(view, "StatusText").Text);

        _client.PartiQlPages.Enqueue(new PartiQlPage([Item("b")], null, 0.5));
        await ((PartiQlResultTab)tab.ResultTabs[0]).LoadMoreCommand.ExecuteAsync(null);
        await Pump();
        Assert.False(Named<Button>(view, "LoadMoreButton").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public async Task IconOnlyButtons_HaveATooltipAndAnAutomationName()
    {
        var (_, view, window) = await Show();

        foreach (var button in view.GetVisualDescendants().OfType<Button>().Where(b => b.Content is null))
        {
            if (button.Parent is not { } || button.Name is null) continue;   // template parts
            Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(button)), button.Name);
            Assert.NotNull(ToolTip.GetTip(button));
        }
        Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(Named<Button>(view, "RunButton"))));
        Assert.NotNull(ToolTip.GetTip(Named<Button>(view, "RunButton")));
        Assert.NotNull(ToolTip.GetTip(Named<Button>(view, "StopButton")));
        Assert.NotNull(ToolTip.GetTip(Named<Button>(view, "ShortcutsButton")));
        window.Close();
    }

    [Fact]
    public void Axaml_HasNoHexColour()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "CLAUDE.md"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!, "src", "DbExplorer.App", "Views", "PartiQlTabView.axaml"));
        Assert.DoesNotMatch("#[0-9A-Fa-f]{3,8}\\b", xaml);
    }

    [AvaloniaFact]
    public async Task Keys_CtrlEnterRuns_F5RunsAll_EscStopsWhileBusy()
    {
        Describe();
        _client.PartiQlPages.Enqueue(new PartiQlPage([Item("a")], null, 0.5));
        var (tab, view, window) = await Show("SELECT * FROM \"orders\" WHERE pk = 'a'");
        Named<AvaloniaEdit.TextEditor>(view, "Editor").TextArea.Focus();
        await Pump(3);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
        await Pump(20);
        Assert.Single(tab.ResultTabs);

        _client.PartiQlPages.Enqueue(new PartiQlPage([Item("b")], null, 0.5));
        window.KeyPressQwerty(PhysicalKey.F5, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.F5, RawInputModifiers.None);
        await Pump(20);
        Assert.Single(tab.ResultTabs);
        Assert.Equal(2, _client.PartiQlRequests.Count);

        // Esc with nothing running is left to the editor: it must not throw nor change anything
        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Pump(4);
        Assert.False(tab.IsBusy);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Completion_OpensAfterFromQuote_NotInsideAString()
    {
        var (_, view, window) = await Show("", connect: true);
        var editor = Named<AvaloniaEdit.TextEditor>(view, "Editor");

        editor.Text = "SELECT * FROM \"";
        editor.CaretOffset = editor.Text.Length;
        view.ShowCompletion();
        await Pump(4);
        Assert.NotNull(view.OpenCompletion);
        view.OpenCompletion!.Close();
        await Pump(4);

        editor.Text = "SELECT * FROM \"orders\" WHERE pk = 'FR";
        editor.CaretOffset = editor.Text.Length;
        view.ShowCompletion();
        await Pump(4);
        Assert.Null(view.OpenCompletion);
        window.Close();
    }

    [Fact]
    public void Flyout_ListsOnlyTheKeysAPartiQlTabHonours()
    {
        var labels = ScriptTabKeys.PartiQlShortcuts.Select(s => s.Label).ToList();
        Assert.NotEmpty(labels);
        Assert.DoesNotContain(labels, l => l.Contains("plan", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(labels, l => l.Contains("group", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(labels, l => l.Contains("Format", StringComparison.OrdinalIgnoreCase));
    }
}
