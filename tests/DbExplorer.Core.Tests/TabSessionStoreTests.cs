using DbExplorer.Core.Config;

namespace DbExplorer.Core.Tests;

public class TabSessionStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbx-tabsession-" + Guid.NewGuid().ToString("N"));
    private string File_ => Path.Combine(_dir, "session.json");

    public TabSessionStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static SavedTabs Sample(Guid a, Guid b) => new(1,
    [
        new SavedTab(SavedTabKind.Table, a, "dbo", "Orders",
            Filters: new() { ["Status"] = "=A", ["Total"] = ">10" }, RawWhere: "id > 3", SortColumn: "Total", SortDescending: true),
        new SavedTab(SavedTabKind.Script, b, ScriptId: Guid.NewGuid(), FilePath: @"C:\tmp\x.sql"),
        new SavedTab(SavedTabKind.Table, b, null, "users"),
    ]);

    [Fact]
    public void Save_ThenLoad_RoundTripsEverythingInOrder()
    {
        var store = new TabSessionStore(File_);
        var saved = Sample(Guid.NewGuid(), Guid.NewGuid());

        Assert.True(store.Save(saved));
        var loaded = store.Load();

        Assert.Null(loaded.Notice);
        var session = Assert.IsType<SavedTabs>(loaded.Session);
        Assert.Equal(1, session.ActiveIndex);
        Assert.Equal(saved.Tabs.Select(t => (t.Kind, t.ConnectionId, t.Schema, t.Table, t.RawWhere, t.SortColumn, t.SortDescending, t.ScriptId, t.FilePath)),
            session.Tabs.Select(t => (t.Kind, t.ConnectionId, t.Schema, t.Table, t.RawWhere, t.SortColumn, t.SortDescending, t.ScriptId, t.FilePath)));
        Assert.Equal(saved.Tabs[0].Filters, session.Tabs[0].Filters);
    }

    [Fact]
    public void Load_MissingFile_IsNoSession_AndNoNotice()
    {
        var loaded = new TabSessionStore(File_).Load();

        Assert.Null(loaded.Session);
        Assert.Null(loaded.Notice);
    }

    [Fact]
    public void Load_EmptySession_IsASession_NotMissing()
    {
        var store = new TabSessionStore(File_);
        store.Save(new SavedTabs(-1, []));

        var loaded = store.Load();

        Assert.NotNull(loaded.Session);
        Assert.Empty(loaded.Session!.Tabs);
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("""{ "ActiveIndex": 0, "Tabs": null }""")]
    [InlineData("""{ "ActiveIndex": 0, "Tabs": [null] }""")]
    [InlineData("""{ "ActiveIndex": 0, "Tabs": [{ "Kind": "Nope", "ConnectionId": "00000000-0000-0000-0000-000000000001" }] }""")]
    public void Load_CorruptFile_IsMovedAside_NoSession_WithANotice(string content)
    {
        File.WriteAllText(File_, content);

        var loaded = new TabSessionStore(File_).Load();

        Assert.Null(loaded.Session);
        Assert.Contains("session.json", loaded.Notice);
        Assert.False(File.Exists(File_));
        Assert.Equal(content, File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "session.json.bad-*"))));
    }

    [Fact]
    public void Load_LockedFile_IsNoSession_AndLeftInPlace()
    {
        File.WriteAllText(File_, "{ }");
        using var locked = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None);

        var loaded = new TabSessionStore(File_).Load();

        Assert.Null(loaded.Session);
        Assert.True(loaded.Unreadable);   // not the same as "no file": the caller must not overwrite it
        Assert.Empty(Directory.GetFiles(_dir, "session.json.bad-*"));
    }

    [Fact]
    public void Load_MissingOrCorruptFile_IsNotFlaggedUnreadable()
    {
        Assert.False(new TabSessionStore(File_).Load().Unreadable);
        File.WriteAllText(File_, "{ broken");
        Assert.False(new TabSessionStore(File_).Load().Unreadable);   // moved aside: the path is free to write again
    }

    [Fact]
    public void Save_NeverThrows_AndReportsFailure()
    {
        File.WriteAllText(File_, "{ }");
        using var locked = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.False(new TabSessionStore(File_).Save(new SavedTabs(-1, [])));
        Assert.False(new TabSessionStore(Path.Combine(_dir, "a\0b", "session.json")).Save(new SavedTabs(-1, [])));
    }

    [Fact]
    public void Save_IsAtomic_NoTempFileLeftBehind_AndCreatesTheFolder()
    {
        var nested = Path.Combine(_dir, "new", "session.json");

        Assert.True(new TabSessionStore(nested).Save(Sample(Guid.NewGuid(), Guid.NewGuid())));
        Assert.True(new TabSessionStore(nested).Save(Sample(Guid.NewGuid(), Guid.NewGuid())));   // overwrite

        Assert.Equal(["session.json"], Directory.GetFiles(Path.GetDirectoryName(nested)!).Select(Path.GetFileName));
    }

    // ---- document tabs (DynamoDB) ----

    private static SavedTab DocumentTab(Guid connection) => new(SavedTabKind.Document, connection, Table: "orders",
        Document: new SavedDocumentQuery("by-status", "c-42", "Between", "2024-01", "2024-12",
        [
            new SavedDocumentFilter("status", "Eq", "paid", "S"),
            new SavedDocumentFilter("total", "Gt", "10", "N"),
        ]));

    [Fact]
    public void OldFile_WithoutDocument_Loads()
    {
        // Written by a build before document tabs: no "Document" property anywhere.
        File.WriteAllText(File_, """
            {
              "ActiveIndex": 1,
              "Tabs": [
                { "Kind": "Table", "ConnectionId": "00000000-0000-0000-0000-000000000001", "Schema": "dbo", "Table": "Orders",
                  "Filters": { "Status": "=A" }, "RawWhere": null, "SortColumn": "Total", "SortDescending": true, "ScriptId": null, "FilePath": null },
                { "Kind": "Script", "ConnectionId": "00000000-0000-0000-0000-000000000002", "ScriptId": "00000000-0000-0000-0000-0000000000aa", "FilePath": "C:\\tmp\\x.sql" }
              ]
            }
            """);

        var loaded = new TabSessionStore(File_).Load();

        Assert.Null(loaded.Notice);
        var session = Assert.IsType<SavedTabs>(loaded.Session);
        Assert.Equal(1, session.ActiveIndex);
        Assert.Equal([SavedTabKind.Table, SavedTabKind.Script], session.Tabs.Select(t => t.Kind));
        Assert.Equal(("dbo", "Orders", "Total", true), (session.Tabs[0].Schema, session.Tabs[0].Table, session.Tabs[0].SortColumn, session.Tabs[0].SortDescending));
        Assert.Equal("=A", session.Tabs[0].Filters!["Status"]);
        Assert.Equal(@"C:\tmp\x.sql", session.Tabs[1].FilePath);
        Assert.All(session.Tabs, t => Assert.Null(t.Document));
    }

    [Fact]
    public void DocumentTab_RoundTrips()
    {
        var store = new TabSessionStore(File_);
        var connection = Guid.NewGuid();
        var saved = new SavedTabs(0, [DocumentTab(connection)]);

        Assert.True(store.Save(saved));
        var text = File.ReadAllText(File_);
        var loaded = store.Load();

        Assert.Contains("\"Kind\": \"Document\"", text);   // by name, like the other kinds: never a number
        var tab = Assert.Single(loaded.Session!.Tabs);
        Assert.Equal((SavedTabKind.Document, connection, "orders", (string?)null), (tab.Kind, tab.ConnectionId, tab.Table, tab.Schema));
        var query = tab.Document!;
        Assert.Equal(("by-status", "c-42", "Between", "2024-01", "2024-12"),
            (query.Index, query.PartitionText, query.SortOp, query.SortText, query.SortText2));
        // Records holding lists compare by reference: compare the fields.
        Assert.Equal([("status", "Eq", "paid", "S"), ("total", "Gt", "10", "N")],
            query.Filters!.Select(f => (f.Name, f.Op, f.Value, f.Type)));
    }

    [Fact]
    public void DocumentTab_StoresNoItemsAndNoCursor()
    {
        var store = new TabSessionStore(File_);

        store.Save(new SavedTabs(0, [DocumentTab(Guid.NewGuid())]));
        var text = File.ReadAllText(File_);

        Assert.DoesNotContain("Items", text);
        Assert.DoesNotContain("Cursor", text);
        Assert.DoesNotContain("LastKey", text);
        Assert.DoesNotContain("Description", text);
    }
}
