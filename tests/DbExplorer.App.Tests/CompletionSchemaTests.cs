using DbExplorer.App.ViewModels;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.Tests;

/// <summary>The schema the autocomplete of a script tab reads: loaded when missing, reloaded after DDL, ranked by use.</summary>
public class CompletionSchemaTests : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private ScriptTabViewModel Tab(Session session, ScriptTabHooks hooks, string text = "") =>
        _t.Track(new ScriptTabViewModel(_t.Config, session, hooks, 1) { Text = text });

    [Fact]
    public async Task ADdlStatement_ReloadsTheSchemaInTheBackground()
    {
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var tab = Tab(session, _t.Hooks with { RefreshSchema = _t.Sessions.RefreshSchemaAsync }, "CREATE TABLE extra (x INTEGER)");
        Assert.DoesNotContain(tab.CompletionSchema!.Tables, t => t.Ref.Name == "extra");

        await tab.RunScriptAsync();
        Assert.NotNull(tab.SchemaReload);
        await tab.SchemaReload!.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Contains(tab.CompletionSchema!.Tables, t => t.Ref.Name == "extra");
    }

    [Fact]
    public async Task AQueryWithoutDdl_DoesNotReload()
    {
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var calls = 0;
        var tab = Tab(session, _t.Hooks with { RefreshSchema = (_, _) => { calls++; return Task.CompletedTask; } }, "SELECT * FROM t");

        await tab.RunScriptAsync();

        Assert.Equal(0, calls);
    }

    [Fact]
    public void ASessionWithoutSchema_IsLoadedOnce_WhenTheCompletionAsks()
    {
        var empty = new Session(_t.Config, DriverFactory.For(_t.Config.Kind), []);
        var calls = new List<Guid>();
        var tab = Tab(empty, _t.Hooks with { RefreshSchema = (id, _) => { calls.Add(id); return Task.CompletedTask; } });

        Assert.NotNull(tab.CompletionSchema);   // answers at once, with what is there (nothing): never waits
        _ = tab.CompletionSchema;

        Assert.Equal([_t.Config.Id], calls);
        empty.Dispose();
    }

    [Fact]
    public async Task TablesThatRan_RankFirst()
    {
        var session = await _t.Sessions.GetOrOpenAsync(_t.Config, CancellationToken.None);
        var usage = new TableUsage();
        var tab = Tab(session, _t.Hooks with { Usage = usage }, "SELECT * FROM t");

        await tab.RunScriptAsync();

        var schema = tab.CompletionSchema!;
        Assert.Equal(1, schema.UsageOf(new TableRef(null, "t")));
        var items = SqlCompletion.Complete("SELECT * FROM ", 14, schema, DbKind.Sqlite);
        Assert.Equal("t", items.First(i => i.Kind == CompletionKind.Table).Label);
    }
}
