using DbExplorer.Core.Drivers;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public class SqlCompletionRoutinesTests
{
    private static readonly TableInfo Orders = new(
        new TableRef("public", "orders"), false,
        [
            new ColumnInfo("id", "integer", typeof(int), false, true, 0),
            new ColumnInfo("total", "numeric", typeof(decimal), true, false, 1, "Amount with taxes"),
        ],
        [], [], "One row per customer order");

    private static readonly RoutineInfo PgTax = new(new TableRef("public", "tax"), RoutineKind.Function, "amount numeric", 1,
        "amount numeric, rate numeric DEFAULT 0.2", "numeric");

    private static readonly RoutineInfo PgPurge = new(new TableRef("public", "purge"), RoutineKind.Procedure, "days integer", 2,
        "days integer");

    private static readonly RoutineInfo PgSalesFn = new(new TableRef("sales", "margin"), RoutineKind.Function, "x numeric", 3,
        "x numeric", "numeric");

    private static readonly ICompletionSchema Pg = new TableListSchema([Orders], null, [PgTax, PgPurge, PgSalesFn]);

    private static readonly ICompletionSchema Ss = new TableListSchema([], null,
    [
        new RoutineInfo(new TableRef("dbo", "Purge"), RoutineKind.Procedure, Parameters: "@days int", ReturnType: null),
        new RoutineInfo(new TableRef("sales", "Close"), RoutineKind.Procedure, Parameters: "", ReturnType: null),
        new RoutineInfo(new TableRef("dbo", "Tax"), RoutineKind.Function, Parameters: "@amount decimal(10,2)", ReturnType: "decimal(10,2)"),
    ]);

    private static IReadOnlyList<CompletionItem> Run(string sqlWithCaret, DbKind kind, ICompletionSchema schema)
    {
        var caret = sqlWithCaret.IndexOf('|');
        return SqlCompletion.Complete(sqlWithCaret.Remove(caret, 1), caret, schema, kind);
    }

    [Fact]
    public void Expression_OffersUserFunctions_WithSignatureAndReturnType()
    {
        var items = Run("SELECT ta| FROM orders", DbKind.Postgres, Pg);

        var tax = Assert.Single(items, i => i.Label == "tax");
        Assert.Equal(CompletionKind.Function, tax.Kind);
        Assert.Equal("tax(", tax.Text);
        Assert.Equal("numeric", tax.Detail);
        Assert.Contains("public.tax(amount numeric, rate numeric DEFAULT 0.2) → numeric", tax.Description);
        Assert.DoesNotContain(items, i => i.Label == "purge");   // a procedure is not an expression
    }

    [Fact]
    public void Expression_FunctionOfAnotherSchema_IsQualified()
    {
        var items = Run("SELECT mar|", DbKind.Postgres, Pg);
        Assert.Contains(items, i => i.Label == "margin" && i.Text == "sales.margin(");
    }

    [Fact]
    public void AfterSchemaDot_OffersThatSchemasFunctions()
    {
        var items = Run("SELECT sales.|", DbKind.Postgres, Pg);
        Assert.Contains(items, i => i.Label == "margin" && i.Text == "margin(");
        Assert.DoesNotContain(items, i => i.Label == "tax");
    }

    [Fact]
    public void AfterCall_OffersProcedures_NotFunctions()
    {
        var items = Run("CALL |", DbKind.Postgres, Pg);

        var purge = Assert.Single(items, i => i.Label == "purge");
        Assert.Equal("purge(", purge.Text);
        Assert.Equal("procedure", purge.Detail);
        Assert.Contains("public.purge(days integer)", purge.Description);
        Assert.DoesNotContain(items, i => i.Label == "tax");
    }

    [Fact]
    public void SqlServer_AfterExec_OffersProceduresWithoutParenthesis()
    {
        foreach (var verb in new[] { "EXEC", "exec", "EXECUTE" })
        {
            var items = Run(verb + " |", DbKind.SqlServer, Ss);
            Assert.Contains(items, i => i.Label == "Purge" && i.Text == "Purge");   // dbo is the default schema
            Assert.Contains(items, i => i.Label == "Close" && i.Text == "sales.Close");
            Assert.DoesNotContain(items, i => i.Label == "Tax");
        }
    }

    [Fact]
    public void SqlServer_AfterExecSchemaDot_OffersThatSchemasProcedures()
    {
        var items = Run("EXEC sales.|", DbKind.SqlServer, Ss);
        Assert.Contains(items, i => i.Label == "Close" && i.Text == "Close");
        Assert.DoesNotContain(items, i => i.Label == "Purge");
    }

    [Fact]
    public void SqlServer_ScalarFunction_IsInsertedWithItsSchema()
    {
        var items = Run("SELECT Ta|", DbKind.SqlServer, Ss);
        var tax = Assert.Single(items, i => i.Label == "Tax");
        Assert.Equal("dbo.Tax(", tax.Text);
        Assert.Contains("dbo.Tax(@amount decimal(10,2)) → decimal(10,2)", tax.Description);
    }

    [Fact]
    public void CallIsNotAProcedureWordOnSqlServer()
    {
        var items = Run("CALL |", DbKind.SqlServer, Ss);
        Assert.DoesNotContain(items, i => i.Label == "Purge");
    }

    [Fact]
    public void Overloads_AreOneEntry_ListedInTheDetail()
    {
        var other = PgTax with { Id = 9, Arguments = "amount integer", Parameters = "amount integer" };
        var schema = new TableListSchema([], null, [PgTax, other]);

        var tax = Assert.Single(Run("SELECT ta|", DbKind.Postgres, schema), i => i.Label == "tax");
        Assert.Contains("2 overloads", tax.Description);
        Assert.Contains("public.tax(amount integer) → numeric", tax.Description);
    }

    [Fact]
    public void TableAndColumnComments_AreInTheDetailPane()
    {
        var table = Assert.Single(Run("SELECT * FROM ord|", DbKind.Postgres, Pg), i => i.Label == "orders");
        Assert.Contains("One row per customer order", table.Description);

        var column = Assert.Single(Run("SELECT tot| FROM orders", DbKind.Postgres, Pg), i => i.Label == "total");
        Assert.Contains("Amount with taxes", column.Description);

        var id = Assert.Single(Run("SELECT i| FROM orders", DbKind.Postgres, Pg), i => i.Label == "id");
        Assert.DoesNotContain("Amount", id.Description);
    }

    // ---- drivers: comments and signatures come from the same bulk queries ----

    [Fact]
    public void Postgres_SchemaQueries_ReadCommentsByJoin()
    {
        Assert.Contains("pg_description", PostgresDriver.RelationsQuery);
        Assert.Contains("d.objsubid = 0", PostgresDriver.RelationsQuery);
        Assert.Contains("d.objsubid = a.attnum", PostgresDriver.ColumnsQuery);
        Assert.Contains("pg_get_function_arguments", PostgresDriver.RoutinesQuery);
        Assert.Contains("pg_get_function_result", PostgresDriver.RoutinesQuery);
    }

    [Fact]
    public void SqlServer_SchemaQueries_ReadMsDescription()
    {
        Assert.Contains("MS_Description", SqlServerDriver.ObjectsQuery);
        Assert.Contains("ep.minor_id = 0", SqlServerDriver.ObjectsQuery);
        Assert.Contains("ep.minor_id = c.column_id", SqlServerDriver.ColumnsQuery);
        Assert.Contains("sys.parameters", SqlServerDriver.RoutineParametersQuery);
    }

    [Fact]
    public void MySql_SchemaQueries_ReadComments()
    {
        Assert.Contains("TABLE_COMMENT", MySqlDriver.TablesQuery);
        Assert.Contains("COLUMN_COMMENT", MySqlDriver.ColumnsQuery);
        Assert.Contains("DTD_IDENTIFIER", MySqlDriver.RoutinesQuery);
        Assert.Contains("information_schema.PARAMETERS", MySqlDriver.RoutineParametersQuery);
    }

    // ---- the routine cache written before signatures existed ----

    [Fact]
    public void RoutineCache_OldFileWithoutSignatures_StillLoads()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dbx-routines-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var id = Guid.NewGuid();
            File.WriteAllText(Path.Combine(dir, id.ToString("N") + ".routines.json"),
                """[{"Ref":{"Schema":"public","Name":"tax"},"Kind":1,"Arguments":"amount numeric","Id":12}]""");

            var r = Assert.Single(new MetadataCache(dir).LoadRoutines(id));
            Assert.Equal("tax", r.Ref.Name);
            Assert.Equal(RoutineKind.Function, r.Kind);
            Assert.Null(r.Parameters);
            Assert.Null(r.ReturnType);
            Assert.Equal("amount numeric", r.Signature);   // falls back on the identity arguments
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void RoutineCache_RoundTripsSignatures()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dbx-routines-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cache = new MetadataCache(dir);
            var id = Guid.NewGuid();
            cache.SaveRoutines(id, [PgTax]);

            Assert.Equal(PgTax, Assert.Single(cache.LoadRoutines(id)));
            Assert.DoesNotContain("\"Signature\"", File.ReadAllText(Path.Combine(dir, id.ToString("N") + ".routines.json")));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
