using System.Diagnostics;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using Xunit.Abstractions;

namespace DbExplorer.Core.Tests;

/// <summary>Joins from foreign keys, * expansion, CTE and derived-table columns, ranking, the detail pane and snippets.</summary>
public class SqlCompletionSmartTests(ITestOutputHelper output)
{
    private static ColumnInfo Col(string name, string type, int ordinal, bool pk = false, bool nullable = true) =>
        new(name, type, typeof(object), nullable, pk, ordinal);

    private static ForeignKeyInfo Fk(string name, string column, string table, string refColumn = "id") =>
        new(name, [column], new TableRef("public", table), [refColumn]);

    private static readonly TableInfo Customers = new(new TableRef("public", "customers"), false,
        [Col("id", "integer", 0, pk: true, nullable: false), Col("name", "text", 1)], [], []);

    private static readonly TableInfo Orders = new(new TableRef("public", "orders"), false,
        [Col("id", "integer", 0, pk: true, nullable: false), Col("customer_id", "integer", 1), Col("total", "numeric", 2)],
        [Fk("fk_orders_customer", "customer_id", "customers")], []);

    private static readonly TableInfo OrderItems = new(new TableRef("public", "order_items"), false,
        [Col("id", "integer", 0, pk: true), Col("order_id", "integer", 1), Col("product_id", "integer", 2), Col("qty", "integer", 3)],
        [Fk("fk_items_order", "order_id", "orders"), Fk("fk_items_product", "product_id", "products")], []);

    private static readonly TableInfo Products = new(new TableRef("public", "products"), false,
        [Col("id", "integer", 0, pk: true), Col("label", "text", 1)], [], []);

    private static readonly TableInfo Audit = new(new TableRef("public", "audit"), false, [Col("id", "integer", 0)], [], []);

    private static readonly ICompletionSchema Schema = new TableListSchema([Audit, Customers, Orders, OrderItems, Products]);

    private static IReadOnlyList<CompletionItem> Run(string sqlWithCaret, ICompletionSchema? schema = null, DbKind kind = DbKind.Postgres, bool snippets = false)
    {
        var caret = sqlWithCaret.IndexOf('|');
        var sql = sqlWithCaret.Remove(caret, 1);
        return SqlCompletion.Complete(sql, caret, schema ?? Schema, kind, snippets: snippets);
    }

    private static string[] Labels(IEnumerable<CompletionItem> items, CompletionKind kind) =>
        items.Where(i => i.Kind == kind).Select(i => i.Label).ToArray();

    // ---- joins ----

    [Fact]
    public void AfterJoin_RelatedTablesComeFirst_WithWholeJoinItems()
    {
        var items = Run("SELECT * FROM orders o JOIN |");

        Assert.Equal(CompletionKind.Join, items[0].Kind);
        var joins = Labels(items, CompletionKind.Join);
        Assert.Contains("customers AS c ON c.id = o.customer_id", joins);
        Assert.Contains("order_items AS oi ON oi.order_id = o.id", joins);   // the other direction
        var tables = Labels(items, CompletionKind.Table);
        Assert.Equal(["customers", "order_items"], tables.Take(2).Order().ToArray());
        Assert.True(Array.IndexOf(tables, "audit") > 1);
    }

    [Fact]
    public void JoinItem_FiltersOnTheTableName_AndUsesTheTableNameWhenThereIsNoAlias()
    {
        var items = Run("SELECT * FROM orders JOIN cu|");

        Assert.Equal("customers AS c ON c.id = orders.customer_id", items[0].Text);
        Assert.Equal("customers", items[0].Filter);
        Assert.Contains("fk_orders_customer", items[0].Description);
    }

    [Fact]
    public void JoinAlias_AvoidsTheAliasesAlreadyTaken()
    {
        var items = Run("SELECT * FROM orders c JOIN cus|");

        Assert.Equal("customers AS c2 ON c2.id = c.customer_id", items[0].Text);
    }

    [Fact]
    public void AfterOn_OffersTheConditionsOfTheForeignKeys_BothDirections()
    {
        var items = Run("SELECT * FROM orders o JOIN customers c ON |");
        Assert.Equal("c.id = o.customer_id", items[0].Text);
        Assert.Equal(CompletionKind.Join, items[0].Kind);

        var reverse = Run("SELECT * FROM order_items i JOIN orders o ON |");
        Assert.Equal("o.id = i.order_id", reverse[0].Text);
        Assert.Contains(reverse, i => i.Kind == CompletionKind.Column);   // the columns still follow
    }

    [Fact]
    public void AfterOn_WithoutAForeignKey_OffersColumnsOnly() =>
        Assert.DoesNotContain(Run("SELECT * FROM orders o JOIN audit a ON |"), i => i.Kind == CompletionKind.Join);

    [Fact]
    public void AliasFor_UsesInitials() =>
        Assert.Equal(["oi", "od", "c2", "c2", "t"], new[] { "order_items", "OrderDetails", "customers", "clients", "123" }
            .Select(n => SqlCompletion.AliasFor(n, ["c"])).ToArray());

    // ---- * expansion ----

    [Fact]
    public void Star_ExpandsToTheColumnList()
    {
        var single = Run("SELECT *| FROM customers");
        var item = Assert.Single(single);
        Assert.Equal(CompletionKind.Expansion, item.Kind);
        Assert.Equal("id, name", item.Text);
        Assert.Equal("SELECT ".Length, item.ReplaceStart);
        Assert.Equal(1, item.ReplaceLength);
        Assert.Equal("*", item.Filter);

        Assert.Equal("o.id, o.customer_id, o.total, c.id, c.name",
            Run("SELECT *| FROM orders o JOIN customers c ON c.id = o.customer_id").Single().Text);
        Assert.Equal("c.id, c.name", Run("SELECT o.id, c.*| FROM orders o JOIN customers c ON c.id = o.customer_id").Single().Text);
    }

    [Fact]
    public void QualifiedStar_ReplacesTheQualifierToo()
    {
        var sql = "SELECT c.*| FROM customers c";
        var item = Run(sql).Single();

        Assert.Equal("SELECT ".Length, item.ReplaceStart);
        Assert.Equal(3, item.ReplaceLength);
        Assert.Equal("c.*", item.Filter);
    }

    [Theory]
    [InlineData("SELECT count(*| FROM orders")]
    [InlineData("SELECT * FROM orders WHERE total *|")]
    [InlineData("SELECT * FROM unknown_table *|")]
    public void StarOutsideTheSelectList_IsNotExpanded(string sql) =>
        Assert.DoesNotContain(Run(sql), i => i.Kind == CompletionKind.Expansion);

    // ---- CTE and derived tables ----

    [Fact]
    public void CteColumns_AreOfferedAfterItsName()
    {
        var items = Run("WITH c AS (SELECT id, total AS amount, count(*) n FROM orders) SELECT c.| FROM c");

        Assert.Equal(["id", "amount", "n"], Labels(items, CompletionKind.Column));
        Assert.Equal("integer", items[0].Detail);   // typed from the source table
    }

    [Fact]
    public void CteWithAColumnList_AndCteNamesInFrom()
    {
        Assert.Equal(["a", "b"], Labels(Run("WITH c (a, b) AS (SELECT id, total FROM orders) SELECT c.| FROM c"), CompletionKind.Column));

        var from = Run("WITH recent AS (SELECT * FROM orders) SELECT * FROM rec|");
        Assert.Equal("recent", from[0].Label);
        Assert.Equal("CTE", from[0].Detail);
        Assert.Equal(["id", "customer_id", "total"], Labels(Run("WITH recent AS (SELECT * FROM orders) SELECT r.| FROM recent r"), CompletionKind.Column));
    }

    [Fact]
    public void DerivedTableColumns_AreOfferedThroughItsAlias()
    {
        Assert.Equal(["customer_id", "spent"],
            Labels(Run("SELECT d.| FROM (SELECT customer_id, sum(total) AS spent FROM orders GROUP BY customer_id) d"), CompletionKind.Column));
        Assert.Contains("spent", Labels(Run("SELECT | FROM (SELECT o.customer_id, sum(o.total) spent FROM orders o) AS d"), CompletionKind.Column));
    }

    // ---- ranking ----

    [Fact]
    public void Ranking_PrefixThenWordStartsThenSubstringThenFuzzy()
    {
        Assert.Equal((CompletionMatch.Prefix, 0), CompletionMatch.Of("ord", "orders"));
        Assert.Equal(CompletionMatch.WordStart, CompletionMatch.Of("oi", "order_items")!.Value.Tier);
        Assert.Equal(CompletionMatch.WordStart, CompletionMatch.Of("ordit", "order_items")!.Value.Tier);
        Assert.Equal(CompletionMatch.WordStart, CompletionMatch.Of("od", "OrderDetails")!.Value.Tier);
        Assert.Equal(CompletionMatch.Substring, CompletionMatch.Of("tem", "order_items")!.Value.Tier);
        Assert.Equal(CompletionMatch.Fuzzy, CompletionMatch.Of("odrs", "orders")!.Value.Tier);
        Assert.Null(CompletionMatch.Of("zz", "orders"));

        var items = Run("SELECT * FROM oi|");
        Assert.Equal("order_items", items.First(i => i.Kind == CompletionKind.Table).Label);
    }

    [Fact]
    public void FrequentTables_LeadTheirTier()
    {
        var usage = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["products"] = 5, ["audit"] = 1 };
        var schema = new TableListSchema(Schema.Tables, usage);

        var tables = Labels(Run("SELECT * FROM |", schema), CompletionKind.Table);

        Assert.Equal(["products", "audit"], tables.Take(2).ToArray());
    }

    [Fact]
    public void TableUsage_CountsTheTablesOfTheStatementsThatRan()
    {
        var usage = new TableUsage();
        var id = Guid.NewGuid();
        usage.Record(id, "SELECT * FROM orders o JOIN customers c ON c.id = o.customer_id", DbKind.Postgres);
        usage.Record(id, "WITH x AS (SELECT 1) UPDATE orders SET total = 0 FROM x", DbKind.Postgres);

        var counts = usage.For(id);
        Assert.Equal(2, counts["ORDERS"]);
        Assert.Equal(1, counts["customers"]);
        Assert.False(counts.ContainsKey("x"));   // a CTE is not a table
        Assert.Empty(usage.For(Guid.NewGuid()));
    }

    // ---- detail pane ----

    [Fact]
    public void Descriptions_TellTypeNullabilityKeysAndSignatures()
    {
        var column = Run("SELECT o.cust| FROM orders o").Single(i => i.Label == "customer_id");
        Assert.Equal("public.orders.customer_id\ninteger · nullable\nreferences public.customers.id", column.Description);

        var id = Run("SELECT o.| FROM orders o").First(i => i.Label == "id");
        Assert.Contains("not null", id.Description);
        Assert.Contains("primary key", id.Description);

        var table = Run("SELECT * FROM order_it|").First(i => i.Kind == CompletionKind.Table);
        Assert.StartsWith("public.order_items\ntable · 4 columns\nid, order_id, product_id, qty", table.Description);

        Assert.StartsWith("COALESCE(", Run("SELECT coales|").First(i => i.Label == "COALESCE").Description);
        Assert.StartsWith("DATEADD(part", Run("SELECT datea|", null, DbKind.SqlServer).First(i => i.Label == "DATEADD").Description);
        Assert.StartsWith("SUBSTRING(text FROM", Run("SELECT substri|").First(i => i.Label == "SUBSTRING").Description);
    }

    // ---- snippets ----

    [Fact]
    public void Snippets_AreOfferedWhereTheyFit_PerEngine()
    {
        var start = Run("sel|", snippets: true);
        Assert.Contains(start, i => i.Kind == CompletionKind.Snippet && i.Label == "sel" && i.Text.StartsWith("SELECT ${1:*}"));
        Assert.Equal("SELECT", start[0].Label);   // the keyword stays first

        Assert.Contains(Run("top|", null, DbKind.SqlServer, snippets: true), i => i.Kind == CompletionKind.Snippet && i.Label == "top");
        Assert.DoesNotContain(Run("top|", null, DbKind.Postgres, snippets: true), i => i.Kind == CompletionKind.Snippet && i.Label == "top");
        Assert.Contains(Run("lim|", null, DbKind.Sqlite, snippets: true), i => i.Kind == CompletionKind.Snippet && i.Label == "limit");
        Assert.Contains(Run("SELECT * FROM orders WHERE exi|", snippets: true), i => i.Label == "exists" && i.Kind == CompletionKind.Snippet);
        Assert.Contains(Run("SELECT * FROM orders o jo|", snippets: true), i => i.Label == "join" && i.Kind == CompletionKind.Snippet);
        Assert.DoesNotContain(Run("sel|"), i => i.Kind == CompletionKind.Snippet);   // only when asked
    }

    [Fact]
    public void SnippetTemplates_ParseIntoTextFieldsAndCaret()
    {
        var parts = SqlSnippets.Parse("WITH ${1:name} AS (${2})\nFROM ${1:name}${0}");

        Assert.Equal(
        [
            new SnippetPart.Text("WITH "), new SnippetPart.Field(1, "name"), new SnippetPart.Text(" AS ("), new SnippetPart.Field(2, ""),
            new SnippetPart.Text(")\nFROM "), new SnippetPart.Field(1, "name"), new SnippetPart.Caret(),
        ], parts);
        Assert.Equal("DELETE FROM table\nWHERE condition", SqlSnippets.Preview(SqlSnippets.For(DbKind.Postgres).Single(s => s.Trigger == "del").Template));
        Assert.All(new[] { DbKind.Postgres, DbKind.SqlServer, DbKind.Sqlite, DbKind.MySql }, k =>
            Assert.Equal(10, SqlSnippets.For(k).Count));
    }

    // ---- schema changes ----

    [Theory]
    [InlineData("CREATE TABLE t (id int)", DbKind.Postgres, true)]
    [InlineData("-- note\nalter table t add c int", DbKind.Sqlite, true)]
    [InlineData("DROP VIEW v", DbKind.MySql, true)]
    [InlineData("EXEC sp_rename 'a', 'b'", DbKind.SqlServer, true)]
    [InlineData("SELECT * INTO copy FROM t", DbKind.SqlServer, true)]
    [InlineData("SELECT * FROM t", DbKind.Postgres, false)]
    [InlineData("INSERT INTO t VALUES (1)", DbKind.Postgres, false)]
    [InlineData("UPDATE t SET note = 'drop table x'", DbKind.Postgres, false)]
    public void SchemaChanges_AreDetected(string sql, DbKind kind, bool expected) =>
        Assert.Equal(expected, SchemaChanges.Changes(sql, kind));

    // ---- speed ----

    [Fact]
    public void LargeSchema_CompletesFast()
    {
        var tables = new List<TableInfo>();
        for (var i = 0; i < 2000; i++)
        {
            var columns = Enumerable.Range(0, 12).Select(c => Col($"col_{c}", "integer", c, pk: c == 0)).ToList();
            ForeignKeyInfo[] fks = i > 0 ? [Fk($"fk_{i}", "col_1", $"table_{i / 2}")] : [];
            tables.Add(new TableInfo(new TableRef(i % 10 == 0 ? "sales" : "public", $"table_{i}"), false, columns, fks, []));
        }
        var schema = new TableListSchema(tables);
        string[] cases =
        [
            "SELECT * FROM table_10 t JOIN |", "SELECT * FROM tab|", "SELECT t.| FROM table_7 t", "SELECT | FROM table_3 a JOIN table_6 b ON |",
            "SELECT * FROM table_1 a JOIN table_2 b ON |", "SELECT *| FROM table_5", "SELECT * FROM tb1|",
        ];
        foreach (var c in cases) Run(c, schema);   // warm up

        var sw = Stopwatch.StartNew();
        const int rounds = 5;
        for (var r = 0; r < rounds; r++)
            foreach (var c in cases) Run(c, schema);
        var perCall = sw.Elapsed.TotalMilliseconds / (rounds * cases.Length);

        output.WriteLine($"{perCall:F2} ms per completion over 2000 tables");
        Assert.True(perCall < 40, $"{perCall:F2} ms per completion");   // target < 10 ms; generous for loaded CI machines
    }
}
