using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.Appearance;
using DbExplorer.App.Settings;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Config;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Sessions;
using Microsoft.Data.Sqlite;

namespace UiShots;

public static class Entry
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<DbExplorer.App.App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).LogToTrace(Avalonia.Logging.LogEventLevel.Warning);
}

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.WriteLine("usage: UiShots <outDir> [scene,scene...] [light|dark]   |   UiShots --dump <outDir>");
            return 1;
        }

        System.Diagnostics.Trace.Listeners.Add(new System.Diagnostics.ConsoleTraceListener());
        AppDomain.CurrentDomain.FirstChanceException += (_, e) => { if (e.Exception is IndexOutOfRangeException) Console.WriteLine(e.Exception.ToString()); };
        var session = HeadlessUnitTestSession.StartNew(typeof(Entry));
        if (args[0] == "--dump")
        {
            await session.Dispatch(() => { Dump(args[1]); return 0; }, CancellationToken.None);
            return 0;
        }

        if (args[0] == "--icon")
        {
            await session.Dispatch(() => { IconMaker.Write(Path.GetFullPath(args[1])); return 0; }, CancellationToken.None);
            return 0;
        }
        if (args[0] == "--scroll")
        {
            await session.Dispatch(async () => { await ScrollBench.Run(args.Length > 1 ? int.Parse(args[1]) : 3); return 0; }, CancellationToken.None);
            return 0;
        }
        if (args[0] == "--tsql")
        {
            await session.Dispatch(() =>
            {
                var def = AvaloniaEdit.Highlighting.HighlightingManager.Instance.GetDefinition("TSQL");
                foreach (var c in def.NamedHighlightingColors) Console.WriteLine($"{c.Name}: fg={c.Foreground} weight={c.FontWeight} style={c.FontStyle}");
                foreach (var r in def.MainRuleSet.Rules) Console.WriteLine($"rule fg={r.Color?.Foreground} name={r.Color?.Name}");
                foreach (var s in def.MainRuleSet.Spans) Console.WriteLine($"span fg={s.SpanColor?.Foreground} name={s.SpanColor?.Name}");
                return 0;
            }, CancellationToken.None);
            return 0;
        }
        if (args[0] == "--res")
        {
            await session.Dispatch(() =>
            {
                foreach (var key in args.Skip(1))
                {
                    var ok = Application.Current!.TryGetResource(key, ThemeVariant.Light, out var v);
                    Console.WriteLine($"{key}: {ok} {v?.GetType().Name} {v}");
                }
                return 0;
            }, CancellationToken.None);
            return 0;
        }
        var outDir = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(outDir);
        var only = args.Length > 1 && args[1] != "all" ? args[1].Split(',').ToHashSet() : null;
        var themes = args.Length > 2 ? [args[2]] : new[] { "light", "dark" };
        await session.Dispatch(async () =>
        {
            foreach (var theme in themes) await Scenes.RunAsync(outDir, theme, only);
            return 0;
        }, CancellationToken.None);
        return 0;
    }

    // Writes the avares:// resources of the theme assemblies (their XAML sources) so the styling can be studied.
    private static void Dump(string dir)
    {
        foreach (var asm in new[] { "Avalonia.Themes.Fluent", "Avalonia.Controls.DataGrid", "AvaloniaEdit" })
        {
            foreach (var uri in Avalonia.Platform.AssetLoader.GetAssets(new Uri($"avares://{asm}/"), null))
            {
                var rel = uri.AbsolutePath.TrimStart('/');
                var target = Path.Combine(dir, asm, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var s = Avalonia.Platform.AssetLoader.Open(uri);
                using var f = File.Create(target);
                s.CopyTo(f);
            }
        }
    }
}

internal sealed class PlainProtector : ISecretProtector
{
    public string Protect(string plain) => "p:" + plain;
    public string Unprotect(string protectedValue) => protectedValue[2..];
}

internal sealed class QuietDialogs : IDialogService
{
    /// <summary>The report the last "Check schema differences" produced (the scenes show it in a real dialog).</summary>
    public SchemaDiffViewModel? LastReport { get; private set; }

    public Task<bool> ShowConnectionDialogAsync(ConnectionDialogViewModel viewModel) => Task.FromResult(false);
    public Task<string?> PromptTextAsync(string title, string label, string initial) => Task.FromResult<string?>(null);
    public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(false);
    public Task<bool> ShowGroupEditorAsync(GroupEditorViewModel viewModel) => Task.FromResult(false);
    public Task ShowSchemaDiffAsync(SchemaDiffViewModel viewModel)
    {
        LastReport = viewModel;
        return Task.CompletedTask;
    }
    public Task<int?> ChooseAsync(string title, string label, IReadOnlyList<string> options) => Task.FromResult<int?>(null);
}

internal sealed class NoFiles : IScriptFiles
{
    public Task<string?> PickSaveAsync(string suggestedName) => Task.FromResult<string?>(null);
    public Task<string?> PickOpenAsync() => Task.FromResult<string?>(null);
}

internal sealed class QuietEditDialogs : IEditDialogs
{
    public Task<SaveChoice> AskSaveDiscardAsync(string title, string message) => Task.FromResult(SaveChoice.Cancel);
    public Task<bool> ShowSqlPreviewAsync(IReadOnlyList<string> statements, string target) => Task.FromResult(false);
    public Task<string[]?> ShowVirtualKeyDialogAsync(VirtualKeyDialogViewModel viewModel) => Task.FromResult<string[]?>(null);
}

/// <summary>A throw-away data dir with a synthetic config (2 folders, 6 connections) and real SQLite files.</summary>
internal sealed class Demo : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "dbx-uishots-" + Guid.NewGuid().ToString("N"));
    public ConnectionConfig Shop { get; }
    public ConnectionConfig Scratch { get; }
    public MainViewModel Main { get; }
    public ConnectionTreeViewModel Tree { get; }
    public SessionManager Sessions { get; }
    public MainWindow Window { get; }
    public QuietDialogs Dialogs { get; } = new();
    public ConnectionConfig Notes { get; }
    public ConnectionConfig NotesArchive { get; }

    /// <param name="withGroups">Adds the linked-group scenes' data: three SQLite "notes" databases (one file missing) and two engine groups.</param>
    public Demo(bool emptyConfig = false, bool withGroups = false, bool withLibrary = false)
    {
        Directory.CreateDirectory(Dir);
        var shopFile = Path.Combine(Dir, "shop.db");
        CreateShop(shopFile);
        var scratchFile = Path.Combine(Dir, "scratch.db");
        CreateScratch(scratchFile);

        ConnectionConfig C(string name, DbKind kind, string? folder, string db, bool ro = false) =>
            new(Det(name), name, kind, folder, kind == DbKind.Sqlite ? null : "db.example.internal", null, db, "app", null, false, true, ro);

        Shop = C("Shop (local)", DbKind.Sqlite, "Production", shopFile);
        Scratch = C("Scratch", DbKind.Sqlite, "Staging", scratchFile);
        Notes = C("Notes", DbKind.Sqlite, null, Path.Combine(Dir, "notes.db"));
        NotesArchive = C("Notes archive", DbKind.Sqlite, null, Path.Combine(Dir, "archive.db"));   // never created: unreachable
        if (withGroups) Exec(Path.Combine(Dir, "notes.db"), """
            CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT, body TEXT, pinned INTEGER);
            CREATE TABLE tags (id INTEGER PRIMARY KEY, label TEXT);
            """);
        var billing = C("Billing", DbKind.Postgres, "Production", "billing");
        var stagingBilling = C("Staging billing", DbKind.Postgres, "Staging", "billing_stg");
        var reports = C("Reports", DbKind.SqlServer, "Staging", "reports");
        var config = emptyConfig
            ? AppConfig.Empty()
            : new AppConfig(
                ["Production", "Staging"],
                [
                    Shop,
                    billing,
                    C("ERP", DbKind.SqlServer, "Production", "erp", ro: true),
                    Scratch,
                    stagingBilling,
                    reports,
                    Notes,
                    .. withGroups ? [NotesArchive] : Array.Empty<ConnectionConfig>(),
                ],
                new())
            {
                Groups = withGroups
                    ?
                    [
                        new ConnectionGroup(Det("group:Notes"), "Notes databases", [Scratch.Id, Notes.Id, NotesArchive.Id]),
                        new ConnectionGroup(Det("group:Billing"), "Billing", [billing.Id, stagingBilling.Id]),
                        new ConnectionGroup(Det("group:Draft"), "Reports (draft)", [reports.Id]),
                    ]
                    : [],
            };

        var protector = new PlainProtector();
        var store = new ConfigStore(Path.Combine(Dir, "config.json"), protector);
        var cache = new MetadataCache(Path.Combine(Dir, "cache"));
        Sessions = new SessionManager(store, cache, protector);
        var status = new StatusModel();
        Window = new MainWindow { Width = 1280, Height = 800 };
        var dialogs = Dialogs;
        Tree = new ConnectionTreeViewModel(store, config, Sessions, status, dialogs, Path.Combine(Dir, "dbeaver"));
        Main = new MainViewModel(Tree, status, cache);
        Main.UseTableTabs(Sessions, new QuietEditDialogs());
        Main.UseScriptTabs(new NoFiles(), null, new QuietEditDialogs());
        if (withLibrary)
        {
            Library = new DbExplorer.Core.Scripting.ScriptLibrary(Path.Combine(Dir, "library"));
            SeedLibrary();
            Main.UseScriptLibrary(Library, new DbExplorer.Core.Scripting.RecentScripts(Path.Combine(Dir, "recent-scripts.json")));
            var sets = new DbExplorer.Core.Scripting.ScriptLibrary(Path.Combine(Dir, "testsets"), DbExplorer.Core.Scripting.ActionSheetFile.Extension);
            var loyalty = sets.CreateFolder(null, "Loyalty");
            sets.CreateFolder(null, "Billing");
            sets.ReserveNew(loyalty, "VIP customers");
            sets.ReserveNew(loyalty, "Points expiry");
            sets.ReserveNew(null, "Smoke test");
            Main.UseTestSets(sets);
        }
        Window.DataContext = Main;
    }

    public DbExplorer.Core.Scripting.ScriptLibrary? Library { get; }

    /// <summary>A few folders and scripts, like a user's library after some weeks.</summary>
    private void SeedLibrary()
    {
        var lib = Library!;
        var reports = lib.CreateFolder(null, "Reports");
        lib.SaveNew(reports, "Best customers", "SELECT c.name, count(*) AS orders\nFROM orders o JOIN customers c ON c.id = o.customer_id\nGROUP BY c.id ORDER BY orders DESC LIMIT 10;\n");
        lib.SaveNew(reports, "Monthly sales", "SELECT strftime('%Y-%m', created) AS month, sum(total) FROM orders GROUP BY month;\n");
        lib.SaveNew(reports, "Orders by status", "SELECT status, count(*) FROM orders GROUP BY status;\n");
        var maintenance = lib.CreateFolder(null, "Maintenance");
        lib.SaveNew(maintenance, "Rebuild indexes", "REINDEX;\n");
        lib.SaveNew(maintenance, "Check integrity", "PRAGMA integrity_check;\n");
        lib.CreateFolder(lib.CreateFolder(null, "Migrations"), "2025");
        lib.SaveNew(null, "Scratch", "SELECT 1;\n");
        lib.SaveNew(null, "Slow orders", "SELECT * FROM orders WHERE total > 90;\n");
    }

    private static Guid Det(string name) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(name)));

    public async Task ConnectAsync()
    {
        foreach (var node in AllConnectionNodes().Where(n => n.Config.Kind == DbKind.Sqlite && !n.Config.Name.StartsWith("Notes")))
            await Tree.ConnectAsync(node);
    }

    public IEnumerable<ConnectionNodeViewModel> AllConnectionNodes() =>
        Tree.Nodes.SelectMany(n => n is FolderNodeViewModel f ? f.Children : [n]).OfType<ConnectionNodeViewModel>();

    public static void Exec(string file, string sql)
    {
        using var c = new SqliteConnection($"Data Source={file};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void CreateScratch(string file) => Exec(file, """
        CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT, body TEXT);
        INSERT INTO notes VALUES (1, 'todo', 'write the report'), (2, 'ideas', NULL);
        """);

    private static void CreateShop(string file) => Exec(file, """
        CREATE TABLE categories (id INTEGER PRIMARY KEY, name TEXT NOT NULL);
        INSERT INTO categories VALUES (1,'Books'),(2,'Games'),(3,'Garden'),(4,'Kitchen'),(5,'Music'),(6,'Toys');
        CREATE TABLE customers (id INTEGER PRIMARY KEY, name TEXT NOT NULL, email TEXT, country TEXT, created DATETIME, vip BOOLEAN, credit REAL);
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 60)
        INSERT INTO customers SELECT i, 'Customer ' || printf('%02d', i), 'customer' || i || '@example.com',
          CASE i % 5 WHEN 0 THEN 'FR' WHEN 1 THEN 'DE' WHEN 2 THEN 'ES' WHEN 3 THEN 'IT' ELSE 'NL' END,
          date('2024-01-01', '+' || (i * 5) || ' days') || ' 09:30:00', i % 7 = 0, CASE WHEN i % 4 = 0 THEN NULL ELSE i * 12.5 END FROM n;
        CREATE TABLE products (id INTEGER PRIMARY KEY, sku TEXT NOT NULL, name TEXT NOT NULL, price REAL, stock INTEGER, category_id INTEGER REFERENCES categories(id));
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 40)
        INSERT INTO products SELECT i, 'SKU-' || printf('%04d', i * 13), 'Product ' || i, round(4.5 + (i * 37 % 900) / 10.0, 2), (i * 11) % 120, i % 6 + 1 FROM n;
        CREATE TABLE orders (
          id INTEGER PRIMARY KEY, customer_id INTEGER REFERENCES customers(id), status TEXT NOT NULL, total REAL,
          currency TEXT, created DATETIME, shipped DATE, paid BOOLEAN, notes TEXT, coupon TEXT, carrier TEXT, tracking_ref TEXT);
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 500)
        INSERT INTO orders SELECT i, (i * 7) % 60 + 1,
          CASE i % 4 WHEN 0 THEN 'open' WHEN 1 THEN 'paid' WHEN 2 THEN 'shipped' ELSE 'closed' END,
          round(5 + (i * 37 % 1000) / 10.0, 2), 'EUR',
          date('2025-01-01', '+' || (i % 300) || ' days') || ' ' || printf('%02d:%02d:00', i % 24, i % 60),
          CASE WHEN i % 4 >= 2 THEN date('2025-01-04', '+' || (i % 300) || ' days') ELSE NULL END,
          i % 4 <> 0, CASE WHEN i % 9 = 0 THEN 'gift wrap, call before delivery' ELSE NULL END,
          CASE WHEN i % 13 = 0 THEN 'SPRING' ELSE NULL END, CASE i % 3 WHEN 0 THEN 'DHL' WHEN 1 THEN 'UPS' ELSE 'Colissimo' END,
          CASE WHEN i % 4 >= 2 THEN 'TRK' || printf('%08d', i * 977) ELSE NULL END FROM n;
        CREATE TABLE order_items (id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES orders(id), product_id INTEGER NOT NULL REFERENCES products(id), quantity INTEGER NOT NULL, unit_price REAL);
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 1200)
        INSERT INTO order_items SELECT i, (i - 1) / 3 + 1, (i * 7) % 40 + 1, i % 5 + 1, round(4.5 + (i * 37 % 900) / 10.0, 2) FROM n;
        CREATE INDEX ix_orders_customer ON orders(customer_id);
        CREATE UNIQUE INDEX ux_products_sku ON products(sku);
        CREATE TABLE wide (id INTEGER PRIMARY KEY, c01 TEXT, c02 TEXT, c03 INTEGER, c04 REAL, c05 TEXT, c06 TEXT, c07 INTEGER, c08 REAL, c09 TEXT, c10 TEXT,
          c11 INTEGER, c12 REAL, c13 TEXT, c14 TEXT, c15 INTEGER, c16 REAL, c17 TEXT, c18 TEXT, c19 DATETIME);
        WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 200)
        INSERT INTO wide SELECT i, 'alpha ' || i, 'beta ' || (i * 3), i * 7, i / 3.0, 'gamma', NULL, i % 17, i * 1.5, 'delta ' || i, 'epsilon', i, i * 0.25,
          'zeta zeta zeta ' || i, 'eta', i * 11, i * 2.5, 'theta ' || i, 'iota', '2025-03-01 10:00:00' FROM n;
        CREATE TABLE audit_log (at DATETIME, who TEXT, action TEXT);
        INSERT INTO audit_log VALUES ('2025-03-01 10:00:00', 'admin', 'login'), ('2025-03-01 10:05:00', 'admin', 'update orders');
        CREATE VIEW v_order_totals AS SELECT customer_id, count(*) AS orders, sum(total) AS total FROM orders GROUP BY customer_id;
        """);

    public void Dispose()
    {
        Window.Close();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
    }
}

internal static partial class Scenes
{
    /// <summary>Popups a scene opened, painted over its window when it is saved (then cleared).</summary>
    internal static readonly List<TopLevel> Overlays = [];

    private static readonly (string Name, Func<Demo, Task<Window?>> Run)[] All =
    [
        ("empty", Empty),
        ("main-table", MainTable),
        ("table-edit", TableEdit),
        ("table-where", TableWhere),
        ("table-structure", TableStructure),
        ("table-structure-wide", TableStructureWide),
        ("table-structure-filter", d => TableStructureFilter(d, "customer")),
        ("table-structure-nomatch", d => TableStructureFilter(d, "zzz")),
        ("grid-selection", GridSelectionScene),
        ("compare", d => CompareScene(d, onlyDifferences: false)),
        ("compare-differences", d => CompareScene(d, onlyDifferences: true)),
        ("export-dialog", d => ExportDialogScene(d, DbExplorer.Core.Export.ExportKind.Csv)),
        ("export-dialog-sql", d => ExportDialogScene(d, DbExplorer.Core.Export.ExportKind.SqlInsert)),
        ("advanced-copy", AdvancedCopyScene),
        ("environment-table", EnvironmentTable),
        ("environment-script", EnvironmentScript),
        ("environment-palette", EnvironmentQuickOpen),
        ("environment-confirm", EnvironmentConfirm),
        ("environment-connection-dialog", EnvironmentConnectionDialog),
        ("script", s => Script(s, false)),
        ("script-error", s => Script(s, true)),
        ("detached-tab", DetachedTab),
        ("tab-drag-ghost", TabDragGhost),
        ("script-caret", ScriptCaret),
        ("script-completion", s => CompletionScene(s, "SELECT c.name, o.total\nFROM orders o\nJOIN customers c ON |")),
        ("script-completion-join", s => CompletionScene(s, "SELECT *\nFROM orders o\nJOIN |")),
        ("script-completion-columns", s => CompletionScene(s, "SELECT o.|\nFROM orders o", down: 1)),
        ("script-empty", ScriptEmpty),
        ("script-result-sets", ScriptResultSets),
        ("script-write-check", ScriptWriteCheck),
        ("action-tab", ActionTab),
        ("action-tab-narrow", ActionTabNarrow),
        ("action-tab-enlarged", ActionTabEnlarged),
        ("action-tab-claude", ActionTabChangedByClaude),
        ("action-tab-checks", ActionTabChecks),
        ("action-tab-minimised", ActionTabMinimised),
        ("script-parameters", ScriptParametersScene),
        ("script-multicursor", ScriptMultiCursor),
        ("script-signature", ScriptSignature),
        ("script-hover", ScriptHover),
        ("script-folding", ScriptFolding),
        ("plan-sqlite", PlanSqlite),
        ("plan-sqlserver", PlanSqlServer),
        ("plan-compare", PlanCompare),
        ("plan-mysql", PlanMySql),
        ("connection-dialog-mysql", MySqlConnectionDialog),
        ("quick-open", QuickOpen),
        ("quick-open-extended", d => QuickOpenWords(d, "billing ord", everywhere: false)),
        ("quick-open-words", d => QuickOpenWords(d, "stg inv", everywhere: true)),
        ("command-palette", d => CommandPaletteScene(d, "")),
        ("command-palette-search", d => CommandPaletteScene(d, "clsoe")),
        ("command-palette-matches", d => CommandPaletteScene(d, "ta")),
        ("command-palette-choices", d => CommandPaletteScene(d, "connect to", step: true)),
        ("connection-dialog", ConnectionDialogScene),
        ("connection-dialog-entra", ConnectionEntraScene),
        ("connection-dialog-ssh", ConnectionSshScene),
        ("connection-dialog-tls", ConnectionTlsScene),
        ("connection-dialog-dynamodb", ConnectionDynamoDbScene),
        ("connection-dialog-role", ConnectionDynamoDbRoleScene),
        ("host-key-dialog", HostKeyScene),
        ("sql-preview", SqlPreview),
        ("virtual-key", VirtualKey),
        ("confirm-dialog", ConfirmDialog),
        ("live-theme-switch", LiveThemeSwitch),
        ("main-table-125", MainTable125),
        ("groups-tree", GroupsTree),
        ("group-editor", GroupEditor),
        ("group-editor-warning", GroupEditorWarning),
        ("group-schema-diff", GroupSchemaDiff),
        ("group-switch-table", GroupSwitchTable),
        ("group-switch-script", GroupSwitchScript),
        ("group-run", GroupRun),
        ("group-run-differences", GroupRunDifferences),
        ("script-library", ScriptLibraryScene),
        ("test-sets", TestSetsScene),
        ("save-script-dialog", SaveScriptDialogScene),
        ("whats-new", WhatsNewScene),
        ("whats-new-cap", d => WhatsNewScene(d, capped: true)),
        ("history", HistoryScene),
        ("search", SearchScripts),
        ("search-data", SearchData),
        ("format-sql", FormatSql),
        ("settings-appearance", d => SettingsDialogScene(d, "appearance")),
        ("settings-editor", d => SettingsDialogScene(d, "editor")),
        ("settings-results", d => SettingsDialogScene(d, "results")),
        ("settings-history", d => SettingsDialogScene(d, "history")),
        ("settings-format", d => SettingsDialogScene(d, "format")),
        ("settings-shortcuts", d => ShortcutsSettingsScene(d, capture: false)),
        ("settings-shortcuts-capture", d => ShortcutsSettingsScene(d, capture: true)),
        ("settings-shortcuts-presets", d => ShortcutsSettingsScene(d, capture: false, preset: "VS Code")),
        ("settings-upgrade", d => SettingsDialogScene(d, "upgrade")),
        ("settings-claude", d => ClaudeSettingsScene(d, bottom: false)),
        ("settings-claude-activity", d => ClaudeSettingsScene(d, bottom: true)),
        ("script-claude", ClaudeProposalScene),
        ("claude-preview", ClaudePreview),
        ("claude-diff", ClaudeDiff),
        ("claude-generate", ClaudeGenerate),
        ("claude-plan", ClaudePlan),
        ("claude-upgrade", ClaudeUpgrade),
        ("upgrade-scripts", d => UpgradeScripts(d, "")),
        ("upgrade-scripts-filter", d => UpgradeScripts(d, "supplier")),
        ("upgrade-scripts-nomatch", d => UpgradeScripts(d, "zzz")),
        ("er-diagram", ErDiagram),
        ("er-diagram-focus", ErDiagramFocus),
        ("er-diagram-hover", ErDiagramHover),
        ("er-diagram-large", ErDiagramLarge),
        ("er-diagram-export", ErDiagramExport),
        ("objects-tree", ObjectsTree),
        ("navigator-dynamodb", d => NavigatorDynamoDb(d, menu: true)),
        ("navigator-dynamodb-tooltip", d => NavigatorDynamoDb(d, menu: false)),
        ("navigator-dynamodb-keys", d => NavigatorDynamoDb(d, menu: false, keys: true)),
        ("document-tab", d => DocumentTab(d, scanConfirm: false)),
        ("document-scan-confirm", d => DocumentTab(d, scanConfirm: true)),
        ("document-structure", d => DocumentTab(d, scanConfirm: false, view: DocumentShot.Structure)),
        ("document-item", d => DocumentTab(d, scanConfirm: false, view: DocumentShot.Item)),
        ("document-edit", d => DocumentEdit(d, EditShot.Valid)),
        ("document-edit-error", d => DocumentEdit(d, EditShot.Error)),
        ("document-edit-conflict", d => DocumentEdit(d, EditShot.Conflict)),
        ("document-delete-confirm", d => DocumentEdit(d, EditShot.DeleteConfirm)),
        ("document-edit-production", d => DocumentEdit(d, EditShot.Production)),
        ("document-edit-menu", d => DocumentEdit(d, EditShot.Menu)),
        ("partiql-write-confirm", d => PartiQlWrite(d, confirm: true)),
        ("partiql-write-result", d => PartiQlWrite(d, confirm: false)),
        ("document-structure-ttl", d => DocumentTab(d, scanConfirm: false, view: DocumentShot.Structure)),
        ("document-structure-ttl-unknown", d => DocumentTab(d, scanConfirm: false, view: DocumentShot.TtlUnknown)),
        ("document-export", d => DocumentTab(d, scanConfirm: false, view: DocumentShot.Export)),
        ("document-sample", d => DocumentTab(d, scanConfirm: false, view: DocumentShot.Sample)),
        ("partiql-tab", d => PartiQlTab(d, PartiQlShot.Tab)),
        ("partiql-scan-warning", d => PartiQlTab(d, PartiQlShot.ScanWarning)),
        ("partiql-load-more", d => PartiQlTab(d, PartiQlShot.LoadMore)),
        ("partiql-error", d => PartiQlTab(d, PartiQlShot.Error)),
        ("partiql-scan-confirm", d => PartiQlTab(d, PartiQlShot.ScanConfirm)),
        ("object-definition", ObjectDefinition),
        ("quick-open-objects", d => QuickOpenObjectsScene(d, "order")),
        ("quick-open-columns", d => QuickOpenObjectsScene(d, "total")),
        ("settings-search", d => SettingsDialogScene(d, "appearance", search: "size")),
        ("main-table-settings", d => Customised(d, MainTable)),
        ("script-settings", d => Customised(d, s => Script(s, false))),
        ("settings-appearance-125", d => Customised(d, s => SettingsDialogScene(s, "appearance"))),
        ("settings-shortcuts-125", d => Customised(d, s => ShortcutsSettingsScene(s, capture: false))),
    ];

    private static string Theme = "light";
    private static string ExportDir = ".";

    public static async Task RunAsync(string outDir, string theme, HashSet<string>? only)
    {
        Theme = theme;
        ExportDir = outDir;
        Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        foreach (var (name, run) in All)
        {
            if (only is not null && !only.Contains(name)) continue;
            using var demo = new Demo(emptyConfig: false, withGroups: name.StartsWith("group"), withLibrary: name is "script-library" or "test-sets" or "save-script-dialog" or "search" or "search-data");
            try
            {
                var window = await run(demo);
                var target = window ?? demo.Window;
                await Task.Delay(250);   // late layout passes (text measured before its final value arrived)
                await Settle();
                Save(target, Path.Combine(outDir, $"{name}-{theme}.png"));
                if (!ReferenceEquals(target, demo.Window)) target.Close();
                Console.WriteLine($"{name}-{theme}");
            }
            catch (Exception e)
            {
                Console.WriteLine($"FAILED {name}-{theme}: {e}");
            }
            finally
            {
                Overlays.Clear();
                // a scene may run under custom settings: the next one starts from the defaults
                SettingsService.Instance = new SettingsService(new AppSettings());
                AppearanceApplier.Apply(new AppSettings());
            }
        }
    }

    public static void Pump()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static void Save(TopLevel window, string path)
    {
        // Several passes with a pause: the headless renderer otherwise hands back a frame from before the last layout settled
        // (wrapped or missing tabs, clipped texts) and the output differs from one run to the next.
        for (var i = 0; i < 12; i++) { window.UpdateLayout(); Pump(); Thread.Sleep(40); }
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame captured");
        if (Scenes.Overlays.Count == 0)
        {
            frame.Save(path);
            return;
        }

        // Popups (the completion list and its detail pane) are top levels of their own: painted over the window where they sit.
        using var composed = new RenderTargetBitmap(frame.PixelSize, frame.Dpi);
        using (var dc = composed.CreateDrawingContext())
        {
            dc.DrawImage(frame, new Rect(frame.Size));
            var origin = window.PointToScreen(new Point());
            foreach (var overlay in Scenes.Overlays)
            {
                for (var i = 0; i < 6; i++) { overlay.UpdateLayout(); Pump(); }
                if (overlay.CaptureRenderedFrame() is not { } part) continue;
                var at = overlay.PointToScreen(new Point()) - origin;
                dc.DrawImage(part, new Rect(at.X / window.RenderScaling, at.Y / window.RenderScaling, part.Size.Width, part.Size.Height));
            }
        }
        composed.Save(path);
        Scenes.Overlays.Clear();
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(40);
            Pump();
        }
    }

    private static async Task Open(Demo d)
    {
        d.Window.Show();
        Pump();
        await d.ConnectAsync();
        // A failed (unreachable) engine, as the tree shows it after a refused connection.
        var failed = d.AllConnectionNodes().First(n => n.Config.Name == "Staging billing");
        failed.State = ConnectionState.Failed;
        failed.ErrorMessage = "could not connect to db.example.internal:5432";
        foreach (var folder in d.Tree.Nodes.OfType<FolderNodeViewModel>()) folder.IsExpanded = true;
        d.Tree.SelectedNode = d.AllConnectionNodes().First(n => n.Config == d.Shop);
        await Settle();
    }

    private static async Task<TableTabViewModel> OpenTable(Demo d, string table)
    {
        var session = d.Sessions.Find(d.Shop.Id)!;
        await d.Main.OpenTable(session, new TableRef(null, table));
        var tab = (TableTabViewModel)d.Main.ActiveTab!;
        for (var i = 0; i < 100 && (tab.IsLoading || tab.Rows.Count == 0); i++) await Task.Delay(20);
        await Settle();
        return tab;
    }

    private static async Task<Window?> Empty(Demo d)
    {
        d.Window.Show();
        await Settle();
        return null;
    }

    private static async Task<Window?> MainTable(Demo d)
    {
        await Open(d);
        await OpenTable(d, "customers");
        var orders = await OpenTable(d, "orders");
        orders.ColumnFilters["status"] = "paid";
        orders.RawWhere = "total > 20";
        await orders.ApplyFiltersAsync();
        await orders.ToggleSortAsync("created");
        await Settle();
        return null;
    }

    private static async Task<Window?> TableWhere(Demo d)
    {
        await Open(d);
        var tab = await OpenTable(d, "orders");
        tab.FiltersVisible = true;
        await Settle();
        var view = d.Window.GetVisualDescendants().OfType<TableTabView>().First();
        view.FindControl<TextBox>("WhereBox")!.Focus();
        d.Window.KeyTextInput("total > 20 and c");
        await Settle();
        if (!view.IsWhereCompletionOpen) throw new InvalidOperationException("no completion list under the WHERE box");
        if (view.WhereCompletionHost is { } host) Overlays.Add(host);
        return null;
    }

    private static async Task<Window?> TableEdit(Demo d)
    {
        await Open(d);
        var tab = await OpenTable(d, "orders");
        tab.SetCell(1, 2, "refunded");
        tab.SetCell(2, 3, "129.90");
        tab.SetCell(4, 8, null);
        tab.DeleteRow(6);
        tab.AddRow();
        tab.ErrorMessage = "no such column: foo";
        tab.CellError = "'abc' is not a valid number for total";
        await Settle();
        return null;
    }

    private static async Task<Window?> TableStructure(Demo d)
    {
        await Open(d);
        await OpenTable(d, "orders");
        d.Window.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "SubTabs").SelectedIndex = 1;
        await Settle();
        return null;
    }

    // 320 columns, 24 foreign keys and 30 indexes: every section of the Structure sub-tab scrolls inside its share.
    private static async Task<Window?> TableStructureWide(Demo d)
    {
        var columns = Enumerable.Range(1, 320).Select(i =>
            $"attribute_{i:000} {(i % 3 == 0 ? "INTEGER" : "TEXT")}" + (i % 3 == 0 && i <= 72 ? " REFERENCES customers(id)" : ""));
        Demo.Exec(d.Shop.Database,
            $"CREATE TABLE wide_facts ({string.Join(", ", columns)}); INSERT INTO wide_facts (attribute_001) VALUES ('x');"
            + string.Concat(Enumerable.Range(1, 30).Select(i => $"CREATE INDEX ix_wide_{i:00} ON wide_facts(attribute_{i:000});")));
        await Open(d);
        await OpenTable(d, "wide_facts");
        d.Window.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "SubTabs").SelectedIndex = 1;
        await Settle();
        // Scrolled to the middle of the columns, as a user would after a few notches.
        var grid = d.Window.GetVisualDescendants().OfType<DataGrid>().First(g => g.Classes.Contains("structure"));
        grid.ScrollIntoView(((System.Collections.IList)grid.ItemsSource)[160], null);
        await Settle();
        return null;
    }

    // The Structure sub-tab with text typed in its filter box: the matching rows of each section, or the "No match" state.
    private static async Task<Window?> TableStructureFilter(Demo d, string filter)
    {
        await Open(d);
        var tab = await OpenTable(d, "orders");
        d.Window.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "SubTabs").SelectedIndex = 1;
        await Settle();
        tab.Structure.FilterText = filter;
        await Settle();
        return null;
    }

    private static async Task<Window?> Script(Demo d, bool error)
    {
        await Open(d);
        await OpenTable(d, "customers");
        var script = d.Main.NewScript()!;
        script.Text = """
            -- Best customers this year
            SELECT c.name, c.country, count(*) AS orders, round(sum(o.total), 2) AS total
            FROM orders o
            JOIN customers c ON c.id = o.customer_id
            WHERE o.status <> 'open'
            GROUP BY c.id
            ORDER BY total DESC
            LIMIT 8;

            UPDATE customers SET vip = 1 WHERE credit > 600;

            """ + (error ? "SELECT * FROM missing_table;" : "SELECT id, name, country, vip, credit, created FROM customers ORDER BY credit DESC;");
        d.Window.Show();
        Pump();
        await script.RunScriptAsync();
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }

    // A script moved to a window of its own.
    private static async Task<Window?> DetachedTab(Demo d)
    {
        await Script(d, error: false);
        d.Main.DetachTab(d.Main.ActiveTab);
        await Settle();
        var window = d.Window.DetachedWindows.Single();
        window.Width = 1000;
        window.Height = 680;
        return window;
    }

    // What follows the pointer while a tab is dragged.
    private static async Task<Window?> TabDragGhost(Demo d)
    {
        await Script(d, error: false);
        var ghost = DragGhost.For(d.Main.ActiveTab!, d.Window.FindControl<TabControl>("DocTabs")!);
        ghost.Show();
        return ghost;
    }

    // A runbook: an introduction, three phases, two connections, a manual step, one passed check, one verified result and a
    // write with its SQL open.
    private static async Task<Window?> ActionTab(Demo d)
    {
        await Open(d);
        var connections = d.Tree.Config.Connections;
        connections[connections.FindIndex(c => c.Id == d.Scratch.Id)] = d.Scratch with { Environment = DbEnvironment.Test };
        ActionCard Card(ConnectionConfig c, string section, string icon, string label, string description, string sql) =>
            new(label, description, c.Id, c.Name, sql) { Section = section, Icon = icon };
        var tab = d.Main.OpenActionSheet(new ActionSheet("Test the loyalty programme",
        [
            Card(d.Scratch, "Prepare", "add", "Insert test notes", "Adds two rows titled 'loyalty'.",
                "INSERT INTO notes (title, body)\nVALUES ('loyalty', 'test row'),\n       ('loyalty', 'second test row');"),
            Card(d.Scratch, "Prepare", "check", "Check the test notes", "Both rows must be there before you go on.",
                "SELECT COUNT(*) AS notes, 0 AS inserted_before FROM notes WHERE title = 'loyalty';") with
            {
                Checks = new([], new ExpectRows(CheckOperator.Equals, 1)),
            },
            Card(d.Shop, "Verify", "flag", "Flag VIP customers", "Sets the flag on every customer above 600 of credit.",
                "UPDATE customers\nSET vip = 1\nWHERE credit > 600;") with { ShowSql = true },
            Card(d.Shop, "Verify", "search", "List the best customers", "Who gets the flag, by credit.",
                "SELECT id, name, country, credit\nFROM customers\nWHERE credit > 600\nORDER BY credit DESC\nLIMIT 4;") with
            {
                Note = "In the shop back office, open Jobs, run \"Loyalty\" and wait for Done before this step.",
            },
            Card(d.Scratch, "Clean up", "delete", "Delete the test notes", "Removes only the rows the insert added.",
                "DELETE FROM notes WHERE title = 'loyalty';"),
        ])
        {
            Description = "Seeds a few loyalty rows, checks who becomes a VIP customer and puts everything back. "
                          + "Run the steps from top to bottom.",
            Icon = "money",
        }, null)!;
        d.Window.Height = 1400;
        d.Window.Show();
        Pump();
        await tab.Cards[1].RunCommand.ExecuteAsync(null);
        tab.Cards[1].IsResultsCollapsed = true;
        await tab.Cards[3].RunCommand.ExecuteAsync(null);
        await Settle();
        return null;
    }

    // The same in a small window.
    private static async Task<Window?> ActionTabNarrow(Demo d)
    {
        await ActionTab(d);
        d.Window.Width = 860;
        d.Window.Height = 900;
        await Settle();
        return null;
    }

    // Claude changed the open tab: a changed step, a new one, a removed one named in the banner with the undo.
    private static async Task<Window?> ActionTabChangedByClaude(Demo d)
    {
        await ActionTab(d);
        var claude = d.Tree.Config.Claude;
        claude.Enabled = true;
        claude.Connections[d.Scratch.Id] = claude.Connections[d.Shop.Id] = ClaudeAccess.SchemaAndData;
        var tab = (ActionTabViewModel)d.Main.ActiveTab!;
        ClaudeAction Keep(ActionCardViewModel c) => new(c.Connection!.Id, c.Label, null, null, c.Id);
        var reply = d.Main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.UpdateActions, TabId: tab.Id, Actions:
        [
            Keep(tab.Cards[0]),
            Keep(tab.Cards[2]),
            Keep(tab.Cards[3]),
            new ClaudeAction(d.Shop.Id, "Count the VIP customers", "Who has the flag now.",
                "SELECT COUNT(*) AS vips FROM customers WHERE vip = 1;") { Section = "Verify", Icon = "user" },
            Keep(tab.Cards[4]) with
            {
                Sql = "DELETE FROM notes\nWHERE title = 'loyalty' AND body LIKE '%test row';",
                Label = "Delete only the test notes",
            },
        ]));
        if (!reply.Ok) throw new InvalidOperationException(reply.Message);
        await Settle();
        return null;
    }

    // Verification steps: a failing comparison filtered on everything, an all-green one, an expected row count that is met.
    private static async Task<Window?> ActionTabChecks(Demo d)
    {
        await Open(d);
        var shop = d.Shop;
        ActionCard Card(string section, string label, string description, string sql, ActionChecks checks) =>
            new(label, description, shop.Id, shop.Name, sql) { Section = section, Checks = checks };
        var tab = d.Main.OpenActionSheet(new ActionSheet("Loyalty checks",
        [
            Card("Flags", "Compare the VIP flags", "Flag expected from the credit, against the one stored.",
                "SELECT name, credit, CASE WHEN credit > 700 THEN 1 ELSE 0 END AS expected, vip AS actual\n" +
                "FROM customers ORDER BY credit DESC LIMIT 5;",
                new([new ActionCheck("actual", CheckOperator.Equals, "expected")])),
            Card("Flags", "Look for negative credit", "Lists the wrong rows: none expected.",
                "SELECT name, credit FROM customers WHERE credit < 0;", new([], new ExpectRows(CheckOperator.Equals, 0))),
            Card("Totals", "Count the customers", "A rule on a column the result does not have.",
                "SELECT COUNT(*) AS customers FROM customers;", new([new ActionCheck("total", CheckOperator.NotNull)])),
            Card("Totals", "Read a missing table", "This one fails.", "SELECT * FROM missing_table;",
                new([], new ExpectRows(CheckOperator.Equals, 0))),
        ])
        {
            Description = "Every step is verified: green when it is right, red when it is not.",
            Icon = "check",
        }, null)!;
        d.Window.Height = 1360;
        d.Window.Show();
        Pump();
        foreach (var card in tab.Cards) await card.RunCommand.ExecuteAsync(null);
        await Settle();
        return null;
    }

    // Minimised steps (a verdict, a failure, a status, idle) around an open one.
    private static async Task<Window?> ActionTabMinimised(Demo d)
    {
        await Open(d);
        var shop = d.Shop;
        ActionCard Card(string section, string label, string sql, bool minimised = true) =>
            new(label, null, shop.Id, shop.Name, sql) { Section = section, Minimised = minimised };
        var tab = d.Main.OpenActionSheet(new ActionSheet("Loyalty clean-up",
        [
            Card("Verify", "Check the VIP flags", "SELECT name, vip AS expected, vip AS actual FROM customers LIMIT 3;") with
            {
                Checks = new([new ActionCheck("actual", CheckOperator.Equals, "expected")]),
            },
            Card("Verify", "Count the orders", "SELECT COUNT(*) AS n FROM orders;"),
            Card("Verify", "Read a missing table", "SELECT * FROM missing_table;"),
            Card("Clean up", "Count the customers", "SELECT COUNT(*) AS n FROM customers;", minimised: false) with
            {
                Description = "Stays open among the minimised ones.",
            },
            Card("Clean up", "Delete old audit rows", "DELETE FROM audit_log WHERE at < '2000-01-01';"),
        ]), null)!;
        d.Window.Show();
        Pump();
        foreach (var card in tab.Cards.Where(c => !c.IsDestructive)) await card.RunCommand.ExecuteAsync(null);
        await Settle();
        return null;
    }

    // One step taking the whole tab to read its result.
    private static async Task<Window?> ActionTabEnlarged(Demo d)
    {
        await ActionTab(d);
        d.Window.Height = 800;
        ((ActionTabViewModel)d.Main.ActiveTab!).Cards[3].IsEnlarged = true;
        await Settle();
        return null;
    }

    // The statement marks: the caret cue on the 2nd statement (bracket, run glyph, faint band), the run marks of the last run,
    // and the rule along the statement of the selected result (the 1st).
    private static async Task<Window?> ScriptCaret(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = """
            -- Customers per country
            SELECT country, count(*) AS customers
            FROM customers
            GROUP BY country;

            SELECT c.name, round(sum(o.total), 2) AS total
            FROM orders o
            JOIN customers c ON c.id = o.customer_id
            GROUP BY c.id
            ORDER BY total DESC
            LIMIT 5;

            UPDATE customers SET vip = 1 WHERE credit > 600;
            """;
        d.Window.Show();
        Pump();
        await script.RunScriptAsync();
        await Settle();
        script.SelectedResultTab = script.Results[0];
        script.CaretOffset = script.Text.IndexOf("JOIN customers", StringComparison.Ordinal) + 5;
        script.RefreshCaretStatementNow();
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }

    // A new script: the editor's own hint while it is empty, the run keys in the results
    private static async Task<Window?> ScriptEmpty(Demo d)
    {
        await Open(d);
        d.Main.NewScript();
        d.Window.Show();
        await Settle();
        Pump();
        return null;
    }

    // One statement that returned two result sets (a SQL Server batch or a procedure): one tab per set, not two grids stacked
    private static async Task<Window?> ScriptResultSets(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "EXEC dbo.CustomerOverview @id = 42;";
        d.Window.Show();
        Pump();
        var statement = new DbExplorer.Core.Scripting.ScriptStatement(script.Text, 0, script.Text.Length);
        var customers = new DbExplorer.Core.Scripting.ResultSet(["id", "name", "country"],
            Enumerable.Range(1, 6).Select(i => new object?[] { i, $"Customer {i}", i % 2 == 0 ? "FR" : "DE" }).ToList(), false);
        var orders = new DbExplorer.Core.Scripting.ResultSet(["order_id", "total", "status"],
            Enumerable.Range(1, 12).Select(i => new object?[] { 1000 + i, i * 17.5, i % 3 == 0 ? "open" : "paid" }).ToList(), false);
        var result = new DbExplorer.App.ViewModels.StatementResultViewModel(1,
            new DbExplorer.Core.Scripting.StatementResult(statement, [customers, orders], null, TimeSpan.FromMilliseconds(14), null), 1000);
        script.ResultTabs.Add(result);
        script.SelectedResultTab = result;
        await Settle();
        Pump();
        return null;
    }

    // F5 on a script with a DELETE without WHERE: the band that asks before anything runs
    private static async Task<Window?> ScriptWriteCheck(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT count(*) FROM orders WHERE status = 'open';\n\nDELETE FROM orders;\n";
        d.Window.Show();
        Pump();
        _ = script.RunScriptAsync();   // waits for the answer: the scene shows the question
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }

    // The band that asks for the parameters of a run, pre-filled with the values of the previous run of the tab
    private static async Task<Window?> ScriptParametersScene(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT id, status, total\nFROM orders\nWHERE status = :status\n  AND total >= :min_total\n  AND (:customer IS NULL OR customer_id = :customer)\nORDER BY total DESC";
        d.Window.Show();
        Pump();
        var first = script.RunScriptAsync();
        await Settle();
        string[] values = ["open", "100"];
        for (var i = 0; i < script.ParameterInputs.Count; i++)
        {
            if (i < values.Length) script.ParameterInputs[i].Text = values[i];
            else script.ParameterInputs[i].IsNull = true;
        }
        script.ParameterInputs[1].SelectedType = DbExplorer.App.ViewModels.ParameterInputViewModel.Types[3];   // Decimal
        script.AcceptParameters();
        await first;
        _ = script.RunScriptAsync();   // waits for the values: the scene shows the band
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }

    // A real estimated plan (SQLite's EXPLAIN QUERY PLAN: no cost, a tree of scans and searches)
    private static async Task<Window?> PlanSqlite(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT c.name, count(*) AS orders, round(sum(o.total), 2) AS total\nFROM orders o\nJOIN customers c ON c.id = o.customer_id\nWHERE o.status <> 'open'\nGROUP BY c.id\nORDER BY total DESC\nLIMIT 8";
        d.Window.Show();
        Pump();
        await script.ShowEstimatedPlanAsync();
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }

    // A SQL Server actual plan built from a showplan document: costs, times, a spill, a bad estimate and a missing index
    private static async Task<Window?> PlanSqlServer(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT TOP 8 c.name, SUM(o.total) AS total\nFROM orders o JOIN customers c ON c.id = o.customer_id\nWHERE o.status <> 'open' AND o.total > 100\nGROUP BY c.id, c.name ORDER BY total DESC";
        d.Window.Show();
        Pump();
        var plan = DbExplorer.Core.Plans.ShowplanParser.Parse(PlanSample.Xml(), DbExplorer.Core.Plans.PlanMode.Actual);
        var tab = new PlanResultTab(plan.Statements.Select(st => (plan, st)).ToList(), DbExplorer.Core.Plans.PlanMode.Actual, DbKind.SqlServer);
        script.ResultTabs.Add(tab);
        script.SelectedResultTab = tab;
        tab.Selected!.SelectedNode = tab.Selected.Nodes.First(n => n.Node.Id == 4);
        await Settle();
        if (Environment.GetEnvironmentVariable("DBX_ZOOM") is { } z) { tab.Zoom = double.Parse(z, System.Globalization.CultureInfo.InvariantCulture); }
        await Settle();
        await Task.Delay(100);
        Pump();
        return null;
    }

    // The same query before and after an index: the plan of the first run is pinned, the second run's plan is compared with it
    private static async Task<Window?> PlanCompare(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT TOP 8 c.name, SUM(o.total) AS total\nFROM orders o JOIN customers c ON c.id = o.customer_id\nWHERE o.status <> 'open' AND o.total > 100\nGROUP BY c.id, c.name ORDER BY total DESC";
        d.Window.Height = 1000;   // a plan comparison wants room: the real window is usually taller than the 800 px of the other shots
        d.Window.Show();
        Pump();
        PlanResultTab Tab(bool indexed)
        {
            var plan = DbExplorer.Core.Plans.ShowplanParser.Parse(PlanSample.Xml(indexed), DbExplorer.Core.Plans.PlanMode.Actual);
            return new PlanResultTab(plan.Statements.Select(st => (plan, st)).ToList(), DbExplorer.Core.Plans.PlanMode.Actual, DbKind.SqlServer) { Host = script };
        }
        var before = Tab(false);
        script.ResultTabs.Add(before);
        before.PinPlanCommand.Execute(null);
        script.ResultTabs.Clear();
        var after = Tab(true);
        script.ResultTabs.Add(after);
        script.SelectedResultTab = after;
        after.ComparePinnedCommand.Execute(null);
        await Settle();
        if (Environment.GetEnvironmentVariable("DBX_STACKED") is { } st) after.Comparison!.Stacked = st == "1";
        // Drag the editor/results splitter up, as a user comparing plans would: the plans get the room.
        if (d.Window.GetVisualDescendants().OfType<GridSplitter>().FirstOrDefault(g => g.Name == "PaneSplitter")?.Parent is Grid panes)
        {
            panes.RowDefinitions[0].Height = new GridLength(150);
            panes.RowDefinitions[2].Height = new GridLength(1, GridUnitType.Star);
        }
        await Settle();
        await Task.Delay(150);
        Pump();
        return null;
    }

    private static async Task<Window?> QuickOpen(Demo d)
    {
        await Open(d);
        await OpenTable(d, "customers");
        d.Main.ShowTablePicker();
        d.Main.QuickOpen!.Query = "ord";
        await Settle();
        return null;
    }

    /// <summary>Several words: Ctrl+T naming another database (the scope extends), or the search of all connections.</summary>
    private static async Task<Window?> QuickOpenWords(Demo d, string query, bool everywhere)
    {
        await Open(d);
        await OpenTable(d, "customers");
        var cache = new MetadataCache(Path.Combine(d.Dir, "cache"));
        foreach (var node in d.AllConnectionNodes().Where(n => n.Config.Name is "Billing" or "Staging billing"))
            cache.Save(node.Config, SampleRoutineDriver.Tables);
        if (everywhere) await d.Main.ShowAllTablesPickerAsync();
        else d.Main.ShowTablePicker();
        d.Main.QuickOpen!.Query = query;
        await d.Main.QuickOpen.Extending;
        await Settle();
        return null;
    }

    private static async Task<Window?> ConnectionDialogScene(Demo d)
    {
        await Open(d);
        var vm = new ConnectionDialogViewModel(new PlainProtector(), ["Production", "Staging"], ["Shop (local)"], null)
        {
            Name = "Billing replica", Host = "billing-replica.example.internal", Database = "billing", User = "report_ro",
        };
        var dialog = new ConnectionDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        vm.TestMessage = "Connected successfully (PostgreSQL 16.2)";
        vm.TestSucceeded = true;
        await Settle();
        return dialog;
    }

    private static async Task<Window?> SqlPreview(Demo d)
    {
        await Open(d);
        await OpenTable(d, "orders");
        var dialog = new SqlPreviewDialog(
        [
            "UPDATE \"orders\" SET \"status\" = 'refunded' WHERE \"id\" = 2;",
            "UPDATE \"orders\" SET \"total\" = 129.90 WHERE \"id\" = 3;",
            "DELETE FROM \"orders\" WHERE \"id\" = 7;",
            "INSERT INTO \"orders\" (\"status\") VALUES ('open');",
        ], "Shop (local) · /data/shop.db");
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    // Opens in the other theme, then switches while the window is showing: everything must follow without being rebuilt.
    private static async Task<Window?> LiveThemeSwitch(Demo d)
    {
        var target = Theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        Application.Current!.RequestedThemeVariant = Theme == "dark" ? ThemeVariant.Light : ThemeVariant.Dark;
        await Open(d);
        await OpenTable(d, "orders");
        d.Main.ShowTablePicker();
        await Settle();
        Application.Current.RequestedThemeVariant = target;
        await Settle();
        return null;
    }

    // 1280x800 at 125 percent scaling leaves 1024x640 device-independent pixels: the layout must still hold.
    private static async Task<Window?> MainTable125(Demo d)
    {
        d.Window.Width = 1024;
        d.Window.Height = 640;
        return await MainTable(d);
    }

    // The navigator with the Groups section: three groups (one with an unreachable member, one under-populated), expanded.
    // The Scripts section with a few folders open and one of its scripts open in a tab.
    private static async Task<Window?> ScriptLibraryScene(Demo d)
    {
        await Open(d);
        var section = d.Tree.Nodes.OfType<ScriptsSectionNodeViewModel>().First();
        foreach (var folder in section.Children.OfType<ScriptFolderNodeViewModel>().Where(f => f.Title is "Reports" or "Maintenance")) folder.IsExpanded = true;
        foreach (var folder in d.Tree.Nodes.OfType<TestSetsSectionNodeViewModel>().Single().Children.OfType<ScriptFolderNodeViewModel>()
                     .Where(f => f.Title == "Loyalty")) folder.IsExpanded = true;
        var path = Path.Combine(d.Library!.Root, "Reports", "Best customers.sql");
        await d.Main.OpenScriptPathAsync(path);
        d.Tree.SelectedNode = d.Tree.FindScriptNode(path);
        await Settle();
        return null;
    }

    // Both library sections in view: the connection folders are folded.
    private static async Task<Window?> TestSetsScene(Demo d)
    {
        await ScriptLibraryScene(d);
        foreach (var folder in d.Tree.Nodes.OfType<FolderNodeViewModel>()) folder.IsExpanded = false;
        d.Tree.SelectedNode = d.Tree.Nodes.OfType<TestSetsSectionNodeViewModel>().Single();
        await Settle();
        return null;
    }

    // Search overlay: scripts scope (an unsaved tab and the library), then the data scope.
    private static async Task<Window?> SearchScripts(Demo d)
    {
        await Open(d);
        var draft = d.Main.NewScript()!;
        draft.Text = "-- draft, not saved yet\nSELECT * FROM orders WHERE status = 'late';\n";
        d.Main.ShowSearch(SearchScope.Scripts);
        var search = d.Main.SearchOverlay!;
        search.Query = "orders";
        await search.SearchAsync();
        search.MoveDown();
        search.MoveDown();
        await Settle();
        return null;
    }

    private static async Task<Window?> SearchData(Demo d)
    {
        await Open(d);
        d.Main.ShowSearch(SearchScope.Data);
        var search = d.Main.SearchOverlay!;
        search.Query = "customer1";
        await search.SearchAsync();
        search.MoveDown();
        await Settle();
        return null;
    }

    // The first save of a script: a name and a folder of the library.
    // A cramped query after Ctrl+Shift+F: one clause per line, the join conditions indented, the comment kept where it was.
    private static async Task<Window?> FormatSql(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = """
            -- Best customers this year
            select c.name,c.country,count(*) as orders,round(sum(o.total),2) as total from orders o join customers c on c.id=o.customer_id left join (select order_id, count(*) n from lines group by order_id) l on l.order_id=o.id where o.status<>'open' and (c.vip=1 or c.credit>600) group by c.id order by total desc limit 8;

            update customers set vip=1,credit=credit+10 where id in (select customer_id from orders where total>100); -- bonus
            """;
        d.Window.Show();
        Pump();
        script.FormatSqlCommand.Execute(null);
        await Settle();
        Pump();
        return null;
    }

    private static async Task<Window?> SaveScriptDialogScene(Demo d)
    {
        await Open(d);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT status, count(*) FROM orders GROUP BY status;\n";
        var vm = new SaveScriptViewModel(d.Library!, "Script 1", Path.Combine(d.Library!.Root, "Reports")) { Name = "Orders by status" };
        var dialog = new SaveScriptDialog(vm);
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    // The What's new window after an update that skipped a few versions: the three groups with scope chips.
    private static Task<Window?> WhatsNewScene(Demo d) => WhatsNewScene(d, capped: false);

    // Same window with more than the cap: scrolled down to the "N older changes" link under the groups.
    private static async Task<Window?> WhatsNewScene(Demo d, bool capped)
    {
        await Open(d);
        DbExplorer.Core.Updates.ChangelogEntry E(string kind, string? scope, string text) => new(kind, scope, text);
        var latest = new DbExplorer.Core.Updates.ChangelogRelease("1.0.52", "2026-12-01",
        [
            E("feat", "editor", "Ctrl+click on a view opens its data, F12 keeps its definition"),
            E("feat", "grid", "A double click on a column border fits the column to its content"),
            E("feat", "claude", "A tab opened by Claude Code comes to the front, with the window"),
            E("feat", "shortcuts", "Keyboard shortcuts can be rebound in Settings"),
            E("fix", "grid", "Column borders are easier to grab"),
            E("fix", "plan", "The estimated plan of a script with several statements shows every statement"),
            E("fix", "tree", "Renaming a folder keeps the connections it holds in their order"),
            E("perf", "tree", "Large schemas open faster in the navigator"),
            E("perf", "grid", "Scrolling a result with many wide columns is smoother"),
        ]);
        var releases = new List<DbExplorer.Core.Updates.ChangelogRelease> { latest };
        if (capped)
            releases.Add(new("1.0.51", "2026-11-28",
                Enumerable.Range(1, 40).Select(i => E("feat", "misc", $"Older change number {i} that is still in the list")).ToList()));
        var vm = new WhatsNewViewModel(releases, "JonathanOll/dbExplorer", from: "1.0.44");
        var dialog = new WhatsNewDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        if (capped)
        {
            dialog.FindControl<ScrollViewer>("Scroller")!.ScrollToEnd();
            await Settle();
        }
        return dialog;
    }

    // The Settings dialog on one page (optionally with a search typed in), over the main window.
    private static async Task<Window?> SettingsDialogScene(Demo d, string page, string? search = null)
    {
        await Open(d);
        var history = new DbExplorer.Core.Scripting.QueryHistory(Path.Combine(d.Dir, "history-settings.jsonl"));
        var now = DateTime.UtcNow;
        for (var i = 0; i < 12; i++)
            history.Append(new DbExplorer.Core.Scripting.HistoryEntry(Guid.NewGuid(), now.AddMinutes(-30 * i), d.Shop.Id, d.Shop.Name, d.Shop.Kind,
                d.Shop.Database, $"SELECT id, status, total FROM orders WHERE customer_id = {i + 1};", 12 + i, 3, null));
        var recording = true;
        var format = new DbExplorer.Core.Scripting.SqlFormatOptions();
        var ctx = new SettingsContext(SettingsService.Instance)
        {
            RecordHistory = new(() => recording, v => recording = v),
            History = history,
            GetFormat = () => format,
            SetFormat = f => format = f,
            Upgrade = new OptionsViewModel(@"C:\repos\app\dbupdate", _ => null, _ => "147 version folders found"),
            AutoUpdateCheck = new(() => true, _ => { }),
            ShowFolders = new(() => true, _ => { }),
            ShowGroups = new(() => true, _ => { }),
            ShowScripts = new(() => true, _ => { }),
        };
        var vm = new SettingsViewModel(ctx, page);
        if (search is not null) vm.SearchText = search;
        var dialog = new SettingsDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    // The Shortcuts page with one row of each state, top of the list: a refused key (Command palette), a custom key (Go to
    // table), an applied key with the AltGr warning (Go to table in all connections) and an unassigned row (navigator). The
    // edits go through the page in this order because each change clears the messages of the rows; the refused one, which
    // changes nothing, comes last. Its own settings service: the overrides do not leak into the next scenes.
    private static async Task<Window?> ShortcutsSettingsScene(Demo d, bool capture, string? preset = null)
    {
        await Open(d);
        var service = new SettingsService(SettingsService.Instance.Current);
        var keys = new KeyBindingService(service);
        var ctx = new SettingsContext(service) { Keys = keys };
        var vm = new SettingsViewModel(ctx, "shortcuts");
        var page = (ShortcutsSettingsPage)vm.SelectedPage!;
        keys.Add("go.table", DbExplorer.Core.Shortcuts.Gesture.Parse("Ctrl+Shift+J"));
        keys.Remove("view.navigator", DbExplorer.Core.Shortcuts.Gesture.Parse("Ctrl+B"));
        await page.AssignAsync("go.table-anywhere", DbExplorer.Core.Shortcuts.Gesture.Parse("Ctrl+Alt+E"));
        await page.AssignAsync("app.command-palette", DbExplorer.Core.Shortcuts.Gesture.Parse("F1"));
        page.SelectedPreset = preset;   // the Apply button enabled, as when a preset was just picked
        var dialog = new SettingsDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        if (capture)
        {
            page.Row("go.search")!.BeginCaptureCommand.Execute(null);
            await Settle();
        }
        return dialog;
    }

    // The Claude Code page: one connection per access level, a production one, and a few logged calls.
    private static async Task<Window?> ClaudeSettingsScene(Demo d, bool bottom)
    {
        await Open(d);
        d.Tree.UpdateConnection(d.Tree.Config.Connections.First(c => c.Name == "Billing") with { Environment = DbEnvironment.Production });
        d.Tree.UpdateConnection(d.Shop with { Environment = DbEnvironment.Development });
        var claude = new ClaudeSettings
        {
            Enabled = true,
            Connections = { [d.Shop.Id] = ClaudeAccess.SchemaAndData, [d.Scratch.Id] = ClaudeAccess.Schema },
        };
        var log = new ClaudeActivityLog(Path.Combine(d.Dir, "claude-activity.jsonl"));
        var now = DateTimeOffset.Now;
        log.Append(new ClaudeActivity(now.AddMinutes(-6), "list_connections", null, null, "ok"));
        log.Append(new ClaudeActivity(now.AddMinutes(-5), "describe_object", d.Shop.Name, "orders", "ok"));
        log.Append(new ClaudeActivity(now.AddMinutes(-4), "query", d.Shop.Name, "SELECT status, count(*) FROM orders GROUP BY status", "ok"));
        log.Append(new ClaudeActivity(now.AddMinutes(-2), "query", d.Scratch.Name, "SELECT * FROM notes", "refused",
            "This connection is schema only: reading data was not allowed by the user."));
        var ctx = new SettingsContext(SettingsService.Instance)
        {
            Claude = new ClaudeSettingsAccess(() => claude, () => d.Tree.Config.Connections, next => { claude = next; return true; }, log,
                ClaudeLauncher.AddCommand(@"C:\Tools\dbExplorer\DbExplorer.exe", @"C:\Users\me\AppData\Roaming\dbExplorer")),
        };
        var dialog = new SettingsDialog { DataContext = new SettingsViewModel(ctx, "claude") };
        dialog.Show(d.Window);
        await Settle();
        if (bottom)
        {
            dialog.GetVisualDescendants().OfType<ClaudePageView>().Single().FindAncestorOfType<ScrollViewer>()!.ScrollToEnd();
            await Settle();
        }
        return dialog;
    }

    // A script tab as Claude Code opens it: named, headed, not executed.
    private static async Task<Window?> ClaudeProposalScene(Demo d)
    {
        await Open(d);
        d.Tree.Config.Claude = new ClaudeSettings { Enabled = true, Connections = { [d.Shop.Id] = ClaudeAccess.Schema } };
        var reply = d.Main.HandleClaudeRequest(new ClaudeAppRequest(ClaudeAppRequest.OpenScript, d.Shop.Id, "late orders",
            "SELECT o.id, o.created, c.name\nFROM orders o\nJOIN customers c ON c.id = o.customer_id\nWHERE o.status = 'paid'\nORDER BY o.created;"));
        if (!reply.Ok) throw new InvalidOperationException(reply.Message);
        await Settle();
        return null;
    }

    // The Upgrade dialog on its script preview, over a throw-away dbupdate tree; narrowed when a search is given. Nothing is run.
    private static async Task<Window?> UpgradeScripts(Demo d, string filter)
    {
        await Open(d);
        var root = Path.Combine(d.Dir, "dbupdate");
        void Add(string folder, string file, string sql)
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
            File.WriteAllText(Path.Combine(root, folder, file), sql);
        }
        Add("v0860-sprint 143", "adj - 002 - Add column ExternalRef on Orders.sql", "ALTER TABLE Orders ADD ExternalRef nvarchar(50) NULL");
        Add("v0860-sprint 143", "adj - 003 - Add covering index on Suppliers.sql", "CREATE INDEX IX_Suppliers ON Suppliers(AccountId)");
        Add("v0860-sprint 143", "fbo - 001 - Backfill supplier balances.sql", "UPDATE Suppliers SET Balance = 0");
        Add("v0860-sprint 143", "mch - 010 - Disable users - Production2.sql", "UPDATE Users SET Active = 0 WHERE Id = 1");
        Add("v0861-sprint 143", "fbo - 002 - Widen supplier name.sql", "ALTER TABLE Suppliers ALTER COLUMN Name nvarchar(400)");
        Add("v0861-sprint 143", "mch - 011 - Refresh views.sql", "SELECT 1");
        var vm = new UpgradeViewModel(DbExplorer.Core.Upgrade.DbUpdateCatalog.Scan(root),
            [new DbExplorer.Core.Upgrade.UpgradeTarget($"This database ({d.Shop.Name})", [d.Shop], null)],
            (_, _) => Task.FromResult<Session?>(null));
        vm.SprintText = "143";
        await vm.LoadCommand.ExecuteAsync(null);
        vm.FilterText = filter;
        var dialog = new UpgradeDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    // A scene under non-default settings: 125 % scale, purple accent, compact rows, a bigger grid font.
    private static async Task<Window?> Customised(Demo d, Func<Demo, Task<Window?>> inner)
    {
        var custom = new AppSettings
        {
            Appearance = new() { UiScalePercent = 125, Accent = AccentPreset.Purple, Density = GridDensity.Compact },
            Results = new() { ThousandsSeparator = true },
        };
        SettingsService.Instance = new SettingsService(custom);
        AppearanceApplier.Apply(custom);
        return await inner(d);
    }

    private static async Task<Window?> GroupsTree(Demo d)
    {
        await Open(d);
        foreach (var group in d.Tree.Nodes.OfType<GroupsSectionNodeViewModel>().SelectMany(s => s.Children)) group.IsExpanded = true;
        d.Tree.SelectedNode = d.Tree.Nodes.OfType<GroupsSectionNodeViewModel>().First().Children[0].Children[0];
        await Settle();
        return null;
    }

    private static async Task<Window?> GroupEditor(Demo d)
    {
        await Open(d);
        var vm = new GroupEditorViewModel(d.Tree.Config, null) { Name = "Notes databases" };
        vm.Add(d.Scratch);
        vm.Add(d.Notes);
        var dialog = new GroupEditorDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    // A group of one database, saved with a clash on the name: the warning and the error band.
    private static async Task<Window?> GroupEditorWarning(Demo d)
    {
        await Open(d);
        var vm = new GroupEditorViewModel(d.Tree.Config, null) { Name = "billing" };
        vm.Add(d.Scratch);
        vm.TryConfirm();
        var dialog = new GroupEditorDialog { DataContext = vm };
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    private static async Task<Window?> GroupSchemaDiff(Demo d)
    {
        await Open(d);
        await d.Tree.CheckSchemaDifferencesAsync(d.Tree.Config.Groups[0]);
        var dialog = new SchemaDiffDialog { DataContext = d.Dialogs.LastReport ?? throw new InvalidOperationException("no report") };
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    // A table tab on "Scratch", a member of the "Notes databases" group: the database selector strip above the tab.
    private static async Task<Window?> GroupSwitchTable(Demo d)
    {
        await Open(d);
        await d.Main.OpenTable(d.Sessions.Find(d.Scratch.Id)!, new TableRef(null, "notes"));
        var tab = (TableTabViewModel)d.Main.ActiveTab!;
        for (var i = 0; i < 100 && (tab.IsLoading || tab.Rows.Count == 0); i++) await Task.Delay(20);
        await Settle();
        return null;
    }

    // A script tab on the same group: the selector replaces the connection badge in the toolbar.
    private static async Task<Window?> GroupSwitchScript(Demo d)
    {
        await Open(d);
        d.Tree.SelectedNode = d.AllConnectionNodes().First(n => n.Config == d.Scratch);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT id, title, body FROM notes ORDER BY id;";
        d.Window.Show();
        Pump();
        await script.RunScriptAsync();
        await Settle();
        return null;
    }

    // Run on group: the same SELECT on three databases (Scratch, Notes and a freshly made archive); Notes has one more column.
    private static Task<Window?> GroupRun(Demo d) => GroupRunCore(d, differences: false);

    private static async Task<Window?> GroupRunCore(Demo d, bool differences)
    {
        Demo.Exec(Path.Combine(d.Dir, "archive.db"), """
            CREATE TABLE notes (id INTEGER PRIMARY KEY, title TEXT, body TEXT);
            INSERT INTO notes VALUES (1, 'todo', 'write the report'), (2, 'ideas', 'ship it'), (3, 'old', 'archived');
            """);
        Demo.Exec(Path.Combine(d.Dir, "notes.db"), """
            INSERT INTO notes VALUES (1, 'todo', 'write the report', 0), (2, 'ideas', NULL, 1), (4, 'new', 'fresh', 0);
            """);
        await Open(d);
        d.Tree.SelectedNode = d.AllConnectionNodes().First(n => n.Config == d.Scratch);
        var script = d.Main.NewScript()!;
        script.Text = "SELECT id, title, body FROM notes ORDER BY id;";
        d.Window.Show();
        Pump();
        await script.RunStatementOnGroupAsync();
        if (differences) script.GroupRun!.ShowDifferences = true;
        await Settle();
        return null;
    }

    private static Task<Window?> GroupRunDifferences(Demo d) => GroupRunCore(d, differences: true);

    // The query history window with a week of statements: one failed, one estimated plan, two connections.
    private static async Task<Window?> HistoryScene(Demo d)
    {
        await Open(d);
        var history = new DbExplorer.Core.Scripting.QueryHistory(Path.Combine(d.Dir, "history.jsonl"));
        var now = DateTime.UtcNow;
        void Add(DbExplorer.Core.Model.ConnectionConfig c, string sql, double minutesAgo, long ms, long? rows, string? error = null,
            DbExplorer.Core.Plans.PlanMode plan = DbExplorer.Core.Plans.PlanMode.None) =>
            history.Append(new DbExplorer.Core.Scripting.HistoryEntry(
                Guid.NewGuid(), now.AddMinutes(-minutesAgo), c.Id, c.Name, c.Kind, c.Database, sql, ms, rows, error, plan));
        Add(d.Shop, "SELECT status, count(*) AS n\nFROM orders\nGROUP BY status\nORDER BY n DESC;", 2400, 14, 4);
        Add(d.Shop, "UPDATE orders SET status = 'shipped'\nWHERE status = 'paid' AND created < date('now', '-3 days');", 1500, 62, 37);
        Add(d.Scratch, "CREATE TABLE tmp_report AS SELECT * FROM notes;", 300, 9, null);
        Add(d.Shop, "SELECT c.name, count(*) AS orders\nFROM orders o JOIN customers c ON c.id = o.customer_id\nGROUP BY c.id ORDER BY orders DESC LIMIT 10;", 95, 1830, 10);
        Add(d.Shop, "SELECT * FROM order_itemz WHERE order_id = 42;", 40, 3, null, "no such table: order_itemz");
        Add(d.Scratch, "DELETE FROM notes WHERE pinned = 0;", 25, 0, null,
            "Refused: this connection is read-only, write statements are not allowed.");
        Add(d.Shop, "SELECT o.id, o.total, c.name\nFROM orders o JOIN customers c ON c.id = o.customer_id\nWHERE o.total > 90;", 6, 22, 128,
            plan: DbExplorer.Core.Plans.PlanMode.Estimated);
        Add(d.Shop, "SELECT * FROM audit_log ORDER BY id DESC LIMIT 100;", 0.2, 11, 100);
        var vm = new DbExplorer.App.ViewModels.HistoryViewModel(
            history, id => d.Tree.Config.Connections.Any(c => c.Id == id), d.Shop.Id, d.Dialogs, (_, _) => Task.CompletedTask, null);
        await vm.LoadAsync();
        vm.Selected = vm.Items.First(i => i.HasError);
        var dialog = new HistoryDialog { DataContext = vm, Width = 980, Height = 640 };
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }

    private static async Task<Window?> ConfirmDialog(Demo d)
    {
        await Open(d);
        // The destructive look of ConfirmAsync(ConfirmRequest): red verb button, red icon, Cancel is the default.
        var window = DbExplorer.App.DialogShell.Create("Delete connection", "IconWarning",
            DbExplorer.App.DialogShell.Message("Delete connection 'Billing'?", "Its saved password is removed. Open tabs on it are closed."),
            [DbExplorer.App.DialogShell.Button("Delete", danger: true), DbExplorer.App.DialogShell.Button("Cancel", isDefault: true, isCancel: true)],
            tone: DbExplorer.App.ViewModels.DialogTone.Danger);
        window.Show(d.Window);
        await Settle();
        return window;
    }

    private static async Task<Window?> VirtualKey(Demo d)
    {
        await Open(d);
        var session = d.Sessions.Find(d.Shop.Id)!;
        var info = session.Schema.First(t => t.Ref.Name == "audit_log");
        var dialog = new VirtualKeyDialog(new VirtualKeyDialogViewModel(info, DbKind.Sqlite, null));
        dialog.Show(d.Window);
        await Settle();
        return dialog;
    }
}
