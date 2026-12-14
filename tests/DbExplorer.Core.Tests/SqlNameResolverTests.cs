using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public class SqlNameResolverTests
{
    private static ColumnInfo Col(string name, string type, int ordinal, bool pk = false) =>
        new(name, type, typeof(object), true, pk, ordinal);

    private static readonly TableInfo Orders = new(
        new TableRef("public", "orders"), false,
        [Col("id", "integer", 0, pk: true), Col("customer_id", "integer", 1), Col("total", "numeric", 2)],
        [new ForeignKeyInfo("fk", ["customer_id"], new TableRef("public", "customers"), ["id"])], []);

    private static readonly TableInfo Customers = new(
        new TableRef("public", "customers"), false, [Col("id", "integer", 0, true), Col("name", "text", 1)], [], []);

    private static readonly ICompletionSchema Pg = new TableListSchema(
    [
        Orders, Customers,
        new TableInfo(new TableRef("public", "order_view"), true, [Col("order_id", "integer", 0)], [], []),
        new TableInfo(new TableRef("sales", "invoices"), false, [Col("id", "integer", 0, true), Col("amount", "numeric", 1)], [], []),
        new TableInfo(new TableRef("public", "Mixed Case"), false, [Col("a b", "text", 0)], [], []),
    ]);

    private static readonly ICompletionSchema Ss = new TableListSchema(
    [
        new TableInfo(new TableRef("dbo", "Order Details"), false, [Col("Qty", "int", 0)], [], []),
        new TableInfo(new TableRef("hr", "Staff"), false, [Col("Name", "nvarchar", 0)], [], []),
    ]);

    private static readonly ICompletionSchema Lite = new TableListSchema(
        [new TableInfo(new TableRef(null, "orders"), false, [Col("id", "INTEGER", 0, true), Col("total", "REAL", 1)], [], [])]);

    /// <summary>Resolves at the position of the first '|' (removed from the text).</summary>
    private static SqlSymbol? At(string marked, ICompletionSchema? schema, DbKind kind = DbKind.Postgres, IReadOnlyList<RoutineInfo>? routines = null)
    {
        var offset = marked.IndexOf('|');
        return SqlNameResolver.ResolveAt(marked.Remove(offset, 1), offset, schema, kind, routines);
    }

    [Fact]
    public void Table_InFrom_IsTheSchemaTable()
    {
        var s = At("SELECT * FROM ord|ers o", Pg)!;
        Assert.Equal(SqlSymbolKind.Table, s.Kind);
        Assert.Same(Orders, s.Table);
        Assert.Equal(14, s.Start);
        Assert.Equal(6, s.Length);
    }

    [Fact]
    public void Table_CaretJustAfterTheName_StillResolves()
    {
        Assert.Same(Orders, At("SELECT * FROM orders|", Pg)!.Table);
    }

    [Fact]
    public void View_IsAView()
    {
        Assert.Equal(SqlSymbolKind.View, At("SELECT * FROM order_v|iew", Pg)!.Kind);
    }

    [Fact]
    public void Table_SchemaQualified_FindsTheOtherSchema()
    {
        var s = At("SELECT * FROM sales.inv|oices", Pg)!;
        Assert.Equal("sales", s.Table!.Ref.Schema);
        Assert.Null(At("SELECT * FROM sa|les.invoices", Pg));
    }

    [Fact]
    public void Column_ThroughAlias()
    {
        var s = At("SELECT o.tot|al FROM orders o", Pg)!;
        Assert.Equal(SqlSymbolKind.Column, s.Kind);
        Assert.Equal("total", s.Column!.Name);
        Assert.Same(Orders, s.Table);
    }

    [Fact]
    public void Column_Unqualified_UniqueMatch()
    {
        var s = At("SELECT na|me FROM orders o JOIN customers c ON c.id = o.customer_id", Pg)!;
        Assert.Same(Customers, s.Table);
        Assert.Equal("name", s.Column!.Name);
    }

    [Fact]
    public void Column_Unqualified_Ambiguous_IsNull()
    {
        Assert.Null(At("SELECT i|d FROM orders o JOIN customers c ON c.id = o.customer_id", Pg));
    }

    [Fact]
    public void Alias_Reference_PointsAtItsDeclaration()
    {
        const string sql = "SELECT o.total FROM orders o";
        var s = SqlNameResolver.ResolveAt(sql, 7, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Alias, s.Kind);
        Assert.Same(Orders, s.Table);
        Assert.Equal(sql.LastIndexOf('o'), s.Declaration);
    }

    [Fact]
    public void Alias_Declaration_WithAs_IsItself()
    {
        const string sql = "SELECT 1 FROM orders AS ord";
        var s = SqlNameResolver.ResolveAt(sql, sql.Length - 1, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Alias, s.Kind);
        Assert.Equal(sql.IndexOf("ord", 20, StringComparison.Ordinal), s.Declaration);
    }

    [Fact]
    public void Cte_ReferenceAndColumns()
    {
        const string sql = "WITH big AS (SELECT id, total FROM orders) SELECT b.total FROM big b";
        var cte = SqlNameResolver.ResolveAt(sql, sql.LastIndexOf("big", StringComparison.Ordinal) + 1, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Cte, cte.Kind);
        Assert.Equal(5, cte.Declaration);
        Assert.True(cte.IsVirtual);

        var column = SqlNameResolver.ResolveAt(sql, sql.IndexOf("b.total", StringComparison.Ordinal) + 3, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Column, column.Kind);
        Assert.Equal("numeric", column.Column!.DataType);
        Assert.True(column.IsVirtual);
    }

    [Fact]
    public void CteColumn_PointsAtItsSelectListItem()
    {
        const string sql = "WITH big AS (SELECT id, total AS amount FROM orders) SELECT b.amount FROM big b";
        var s = SqlNameResolver.ResolveAt(sql, sql.IndexOf("b.amount", StringComparison.Ordinal) + 3, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Column, s.Kind);
        Assert.True(s.IsVirtual);
        Assert.Equal(sql.IndexOf("amount", StringComparison.Ordinal), s.Declaration);
    }

    [Fact]
    public void CteColumn_WithColumnList_PointsAtTheListedName()
    {
        const string sql = "WITH big (a, b) AS (SELECT id, total FROM orders) SELECT b FROM big";
        var s = SqlNameResolver.ResolveAt(sql, sql.LastIndexOf('b', sql.IndexOf(" FROM big", StringComparison.Ordinal)), Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Column, s.Kind);
        Assert.Equal(sql.IndexOf("b)", StringComparison.Ordinal), s.Declaration);
    }

    [Fact]
    public void DerivedTableColumn_PointsAtItsSelectListItem()
    {
        const string sql = "SELECT d.n FROM (SELECT count(*) AS n FROM orders) d";
        var s = SqlNameResolver.ResolveAt(sql, sql.IndexOf("d.n", StringComparison.Ordinal) + 2, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Column, s.Kind);
        Assert.Equal(sql.IndexOf("AS n", StringComparison.Ordinal) + 3, s.Declaration);
    }

    [Fact]
    public void ApplyColumn_AssignedWithEquals_PointsAtItsName()
    {
        // T-SQL "name = expression": the name comes first, and the expression can end on END or ')'.
        const string sql = "SELECT concat('a', newPrice) FROM orders o OUTER APPLY (SELECT newPrice = CASE WHEN o.id > 1 THEN 1 ELSE 2 END) newPrice";
        var s = SqlNameResolver.ResolveAt(sql, sql.IndexOf("newPrice)", StringComparison.Ordinal) + 2, Pg, DbKind.SqlServer)!;
        Assert.Equal(SqlSymbolKind.Column, s.Kind);
        Assert.True(s.IsVirtual);
        Assert.Equal(sql.IndexOf("newPrice =", StringComparison.Ordinal), s.Declaration);
    }

    [Fact]
    public void ApplyColumn_AssignedWithEquals_OnAFunctionCall()
    {
        const string sql = "SELECT moisFactu FROM orders o OUTER APPLY (SELECT moisFactu = convert(date, '01/12/2026', 103)) moisFactu";
        var s = SqlNameResolver.ResolveAt(sql, sql.IndexOf("moisFactu", StringComparison.Ordinal) + 2, Pg, DbKind.SqlServer)!;
        Assert.Equal(SqlSymbolKind.Column, s.Kind);
        Assert.Equal(sql.IndexOf("moisFactu =", StringComparison.Ordinal), s.Declaration);
    }

    [Fact]
    public void Cte_Declaration_IsItself()
    {
        var s = At("WITH b|ig AS (SELECT 1 AS x) SELECT x FROM big", Pg)!;
        Assert.Equal(SqlSymbolKind.Cte, s.Kind);
        Assert.Equal(5, s.Declaration);
    }

    [Fact]
    public void DerivedTable_Alias()
    {
        const string sql = "SELECT d.n FROM (SELECT count(*) AS n FROM orders) d";
        var s = SqlNameResolver.ResolveAt(sql, 7, Pg, DbKind.Postgres)!;
        Assert.Equal(SqlSymbolKind.Alias, s.Kind);
        Assert.Equal(sql.Length - 1, s.Declaration);
        Assert.True(s.IsVirtual);
    }

    [Fact]
    public void Function_BuiltIn_HasSignatureAndDoc()
    {
        var s = At("SELECT coal|esce(total, 0) FROM orders", Pg)!;
        Assert.Equal(SqlSymbolKind.Function, s.Kind);
        Assert.StartsWith("COALESCE(", s.Signature);
        Assert.NotNull(s.Doc);
    }

    [Fact]
    public void Routine_OfTheSchema()
    {
        RoutineInfo[] routines = [new(new TableRef("public", "order_total"), RoutineKind.Function)];
        var s = At("SELECT order_to|tal(id) FROM orders", Pg, routines: routines)!;
        Assert.Equal(SqlSymbolKind.Routine, s.Kind);
        Assert.Same(routines[0], s.Routine);
        Assert.Null(At("SELECT order_to|tal(id) FROM orders", Pg));
    }

    [Fact]
    public void Routine_Executed_SqlServer()
    {
        RoutineInfo[] routines = [new(new TableRef("hr", "Hire"), RoutineKind.Procedure)];
        Assert.Same(routines[0], At("EXEC hr.Hi|re 1", Ss, DbKind.SqlServer, routines)!.Routine);
    }

    [Fact]
    public void Keyword_Literal_Comment_AreNull()
    {
        Assert.Null(At("SEL|ECT * FROM orders", Pg));
        Assert.Null(At("SELECT 'ord|ers' FROM orders", Pg));
        Assert.Null(At("SELECT 1 -- ord|ers\nFROM orders", Pg));
        Assert.Null(At("SELECT * FROM nowh|ere", Pg));
    }

    [Fact]
    public void Quoted_Postgres()
    {
        var s = At("SELECT t.\"a| b\" FROM \"Mixed Case\" t", Pg)!;
        Assert.Equal("a b", s.Column!.Name);
        Assert.Equal("Mixed Case", At("SELECT * FROM \"Mixed| Case\"", Pg)!.Table!.Ref.Name);
    }

    [Fact]
    public void Brackets_SqlServer()
    {
        var s = At("SELECT d.[Q|ty] FROM [dbo].[Order Details] d", Ss, DbKind.SqlServer)!;
        Assert.Equal("Qty", s.Column!.Name);
        var t = At("SELECT * FROM [Order |Details]", Ss, DbKind.SqlServer)!;
        Assert.Equal("Order Details", t.Table!.Ref.Name);
        Assert.Equal("[Order Details]".Length, t.Length);
        Assert.Equal("hr", At("SELECT * FROM hr.St|aff", Ss, DbKind.SqlServer)!.Table!.Ref.Schema);
    }

    [Fact]
    public void Sqlite_TableAndColumn()
    {
        Assert.Equal(SqlSymbolKind.Table, At("select * from or|ders", Lite, DbKind.Sqlite)!.Kind);
        Assert.Equal("total", At("select tot|al from orders where id = 1", Lite, DbKind.Sqlite)!.Column!.Name);
        Assert.Equal("total", At("select orders.tot|al from orders", Lite, DbKind.Sqlite)!.Column!.Name);
    }

    [Fact]
    public void Qualifier_TableName_IsTheTable()
    {
        Assert.Same(Orders, At("SELECT ord|ers.total FROM orders", Pg)!.Table);
        Assert.Equal(SqlSymbolKind.Table, At("SELECT ord|ers.total FROM orders", Pg)!.Kind);
    }

    [Fact]
    public void OnlyTheStatementUnderThePoint()
    {
        Assert.Null(At("SELECT * FROM orders o;\nSELECT o.to|tal FROM customers", Pg));
    }

    [Fact]
    public void InsertInto_TableFollowedByColumnList_IsTheTable()
    {
        Assert.Equal(SqlSymbolKind.Table, At("INSERT INTO ord|ers (id, total) VALUES (1, 2)", Pg)!.Kind);
    }

    [Fact]
    public void NoSchema_OnlyFunctionsAndTheScriptsOwnNames()
    {
        Assert.Null(At("SELECT * FROM ord|ers", null));
        Assert.Equal(SqlSymbolKind.Function, At("SELECT coal|esce(a, 0) FROM orders", null)!.Kind);
        Assert.Equal(SqlSymbolKind.Cte, At("WITH r AS (SELECT 1) SELECT * FROM |r", null)!.Kind);
    }

    [Fact]
    public void OffsetOutOfTheText_IsNull()
    {
        Assert.Null(SqlNameResolver.ResolveAt("SELECT 1", -3, Pg, DbKind.Postgres));
        Assert.Null(SqlNameResolver.ResolveAt("SELECT 1", 99, Pg, DbKind.Postgres));
        Assert.Null(SqlNameResolver.ResolveAt("", 0, Pg, DbKind.Postgres));
    }

    [Fact]
    public void Column_InWhereAndJoinCondition()
    {
        Assert.Equal("customer_id", At("SELECT * FROM orders o JOIN customers c ON c.id = o.custo|mer_id", Pg)!.Column!.Name);
        Assert.Same(Orders, At("SELECT * FROM orders WHERE tot|al > 10", Pg)!.Table);
    }

    [Fact]
    public void UpdateAndDelete_Targets_AreTables()
    {
        Assert.Same(Orders, At("UPDATE ord|ers SET total = 0", Pg)!.Table);
        Assert.Same(Orders, At("DELETE FROM ord|ers WHERE id = 1", Pg)!.Table);
    }
}
