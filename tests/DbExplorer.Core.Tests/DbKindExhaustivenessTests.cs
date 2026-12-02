using DbExplorer.Core.Claude;
using DbExplorer.Core.Claude.Assist;
using DbExplorer.Core.Drivers;
using DbExplorer.Core.Export;
using DbExplorer.Core.Model;
using DbExplorer.Core.Plans;
using DbExplorer.Core.Querying;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Sessions;

namespace DbExplorer.Core.Tests;

/// <summary>
/// Pins what each relational engine gives from the switches on <see cref="DbKind"/>, so that making them name their engines
/// (and refuse any other kind) changes no output.
/// </summary>
public class DbKindExhaustivenessTests
{
    private static readonly DbKind[] Relational = [DbKind.Postgres, DbKind.SqlServer, DbKind.Sqlite, DbKind.MySql];

    public static TheoryData<DbKind> RelationalKinds() => new(Relational);

    [Theory]
    [InlineData(DbKind.SqlServer, "0xAB")]
    [InlineData(DbKind.Postgres, "'\\xAB'")]
    [InlineData(DbKind.Sqlite, "X'AB'")]
    [InlineData(DbKind.MySql, "X'AB'")]
    public void Characterization_Literal_Bytes(DbKind kind, string expected) =>
        Assert.Equal(expected, SqlLiterals.Format(kind, new byte[] { 0xAB }));

    [Theory]
    [InlineData(DbKind.Postgres, "'NaN'")]
    [InlineData(DbKind.Sqlite, "NULL")]
    [InlineData(DbKind.SqlServer, "NULL")]
    [InlineData(DbKind.MySql, "NULL")]
    public void Characterization_Literal_NotFinite(DbKind kind, string expected) =>
        Assert.Equal(expected, SqlLiterals.Format(kind, double.NaN));

    [Theory]
    [InlineData(DbKind.SqlServer, "'01:02:03'")]
    [InlineData(DbKind.Sqlite, "'01:02:03'")]
    [InlineData(DbKind.Postgres, "'01:02:03'")]
    [InlineData(DbKind.MySql, "'01:02:03'")]
    public void Characterization_Literal_TimeSpan(DbKind kind, string expected) =>
        Assert.Equal(expected, SqlLiterals.Format(kind, new TimeSpan(1, 2, 3)));

    [Fact]
    public void Characterization_Literal_NulInPostgresText_IsRefused() =>
        Assert.Throws<ExportException>(() => SqlLiterals.Format(DbKind.Postgres, "a\0b"));

    [Theory]
    [InlineData(DbKind.SqlServer, "{}", ".sqlplan", "SQL Server execution plan")]
    [InlineData(DbKind.Postgres, "{}", ".json", "PostgreSQL plan (JSON)")]
    [InlineData(DbKind.Sqlite, "{}", ".txt", "Query plan (text)")]
    [InlineData(DbKind.MySql, "{}", ".json", "MySQL / MariaDB plan (JSON)")]
    [InlineData(DbKind.MySql, "-> x", ".txt", "Query plan (text)")]
    public void Characterization_PlanFile(DbKind kind, string raw, string extension, string kindName)
    {
        var plan = new QueryPlan { Engine = kind, Mode = PlanMode.Estimated, Raw = raw };
        Assert.Equal(extension, plan.FileExtension);
        Assert.Equal(kindName, plan.FileKindName);
    }

    [Theory]
    [InlineData(DbKind.SqlServer, true)]
    [InlineData(DbKind.Postgres, true)]
    [InlineData(DbKind.MySql, false)]
    [InlineData(DbKind.Sqlite, true)]
    public void Characterization_FloatColumn_IsKeyable(DbKind kind, bool expected) =>
        Assert.Equal(expected, KeyResolver.IsKeyable(new ColumnInfo("c", "float", typeof(double), true, false, 1), kind));

    [Fact]
    public void Characterization_AuthModes()
    {
        Assert.Equal([AuthMode.Password], AuthModes.For(DbKind.Sqlite));
        Assert.Equal([AuthMode.Password, AuthMode.Integrated], AuthModes.For(DbKind.Postgres));
        Assert.Equal([AuthMode.Password, AuthMode.Integrated], AuthModes.For(DbKind.MySql));
        Assert.Equal(7, AuthModes.For(DbKind.SqlServer).Count);
    }

    [Fact]
    public void Characterization_SqliteLexOptions() =>
        Assert.Equal(new SqlLexOptions(BracketIdentifiers: true, LineCommentsEndAtLineFeed: true), SqlLexOptions.For(DbKind.Sqlite));

    [Fact]
    public void Characterization_SqliteKeywords_AreTheSqliteOnes()
    {
        Assert.Contains("AUTOINCREMENT", SqlCompletionVocabulary.Keywords(DbKind.Sqlite));
        Assert.DoesNotContain("AUTOINCREMENT", SqlCompletionVocabulary.Keywords(DbKind.Postgres));
    }

    [Theory]
    [MemberData(nameof(RelationalKinds))]
    public void Characterization_Highlighter_KnowsItsKind(DbKind kind) =>
        Assert.Equal(kind, SqlHighlighter.For(kind).Kind);

    [Theory]
    [InlineData(DbKind.Sqlite, new[] { ":a", "@b", "?3" })]
    [InlineData(DbKind.Postgres, new[] { ":a", "$1" })]
    [InlineData(DbKind.SqlServer, new[] { "@b" })]
    [InlineData(DbKind.MySql, new[] { ":a", "?1" })]
    public void Characterization_ScriptParameters(DbKind kind, string[] expected) =>
        Assert.Equal(expected, ScriptParameters.Find("select :a, @b, $1, ?", kind).Select(p => p.Name).ToArray());

    [Fact]
    public void Characterization_RefuseOtherDatabase_PostgresIsLeftAlone() =>
        Assert.Null(ClaudeSqlPolicy.RefuseOtherDatabase("select * from other.dbo.t", DbKind.Postgres, ["other"]));

    // ---- a kind with no SQL dialect ----

    public static TheoryData<DbKind> NonRelationalKinds() => new(Enum.GetValues<DbKind>().Where(k => !k.IsRelational()));

    /// <summary>Every SQL entry point of Core, with the arguments a caller would pass. Each must refuse a kind without a dialect.</summary>
    public static IEnumerable<(string Name, Func<DbKind, Task> Call)> SqlEntryPoints()
    {
        var emptyResult = new StatementResult(new ScriptStatement("select 1", 0, 8), [], null, TimeSpan.Zero, null);
        return
        [
            ("SqlLexOptions.For", k => Sync(() => SqlLexOptions.For(k))),
            ("SqlLexOptions.Readings", k => Sync(() => SqlLexOptions.Readings(k))),
            ("SqlHighlightVocabulary.For", k => Sync(() => SqlHighlightVocabulary.For(k))),
            ("SqlHighlighter.For", k => Sync(() => SqlHighlighter.For(k))),
            ("SqlCompletionVocabulary.Keywords", k => Sync(() => SqlCompletionVocabulary.Keywords(k))),
            ("SqlCompletionVocabulary.StatementKeywords", k => Sync(() => SqlCompletionVocabulary.StatementKeywords(k))),
            ("SqlCompletionVocabulary.Functions", k => Sync(() => SqlCompletionVocabulary.Functions(k))),
            ("SqlFunctionDocs.Describe", k => Sync(() => SqlFunctionDocs.Describe("abs", k))),
            ("SqlLiterals.Format", k => Sync(() => SqlLiterals.Format(k, new byte[1]))),
            ("KeyResolver.IsKeyable", k => Sync(() => KeyResolver.IsKeyable(new ColumnInfo("c", "int", typeof(int), true, false, 1), k))),
            ("ScriptParameters.Find", k => Sync(() => ScriptParameters.Find("x", k))),
            ("QueryPlan.FileExtension", k => Sync(() => new QueryPlan { Engine = k, Mode = PlanMode.Estimated, Raw = "" }.FileExtension)),
            ("QueryPlan.FileKindName", k => Sync(() => new QueryPlan { Engine = k, Mode = PlanMode.Estimated, Raw = "" }.FileKindName)),
            ("ClaudeSqlPolicy.RefuseOtherDatabase", k => Sync(() => ClaudeSqlPolicy.RefuseOtherDatabase("x", k, []))),
            ("ClaudeRedactor", k => Sync(() => new ClaudeRedactor(k))),
            ("ReadOnlyGuard.IsWrite", k => Sync(() => ReadOnlyGuard.IsWrite("select 1", k))),
            ("TableDataLoader.BeginReadOnlyContextAsync", k => TableDataLoader.BeginReadOnlyContextAsync(null!, k, default)),
            ("ConnectionLink.For", k => Sync(() => ConnectionLink.For(Config(k), DriverFactory.For(DbKind.Sqlite), (_, _, _) => null!))),
            ("DriverFactory.For", k => Sync(() => DriverFactory.For(k))),
            ("PlanCapture.Extract", k => Sync(() => PlanCapture.Extract(emptyResult, k, PlanMode.Estimated))),
        ];
    }

    private static ConnectionConfig Config(DbKind kind) =>
        new(Guid.NewGuid(), "c", kind, null, "h", 1, "d", null, null, false, false, false)
        {
            Ssh = new SshTunnelConfig("jump", 22, "u", SshAuthKind.Password),
        };

    private static Task Sync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private static Task Sync<T>(Func<T> func)
    {
        _ = func();
        return Task.CompletedTask;
    }

    [Theory]
    [MemberData(nameof(NonRelationalKinds))]
    public async Task EveryNonRelationalKind_IsRefusedByEverySqlEntryPoint(DbKind kind)
    {
        foreach (var (name, call) in SqlEntryPoints())
        {
            var e = await Record.ExceptionAsync(() => call(kind));
            Assert.True(e is NotSupportedException, $"{name}({kind}) threw {e?.GetType().Name ?? "nothing"}");
        }
    }

    [Fact]
    public void NotRelational_NamesTheKind() =>
        Assert.Equal("DynamoDb is not a relational engine: it has no SQL dialect.", DbKinds.NotRelational(DbKind.DynamoDb).Message);

    [Fact]
    public void RelationalKinds_StillHighlight_AfterANonRelationalKindWasRefused()
    {
        Assert.Throws<NotSupportedException>(() => SqlHighlighter.For(DbKind.DynamoDb));
        foreach (var kind in Relational) Assert.Equal(kind, SqlHighlighter.For(kind).Kind);
    }

    [Fact]
    public void Display_DynamoDb() => Assert.Equal("Amazon DynamoDB", DbKind.DynamoDb.Display());

    [Fact]
    public void AuthModes_DynamoDb_IsEmpty() => Assert.Empty(AuthModes.For(DbKind.DynamoDb));

    [Fact]
    public void Relational_IsTheFourEngines()
    {
        Assert.Equal([DbKind.Postgres, DbKind.SqlServer, DbKind.Sqlite, DbKind.MySql], DbKinds.Relational);
        Assert.All(DbKinds.Relational, k => Assert.True(k.IsRelational()));
        Assert.False(DbKind.DynamoDb.IsRelational());
    }

    [Fact]
    public void ReadOnlyGuard_IsWrite_KindAgnostic_IgnoresDynamoDb()
    {
        Assert.True(ReadOnlyGuard.IsWrite("delete from t"));
        Assert.False(ReadOnlyGuard.IsWrite("select 1"));
    }
}
