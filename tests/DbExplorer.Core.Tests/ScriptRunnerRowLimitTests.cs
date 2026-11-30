using System.Data;
using System.Data.Common;
using DbExplorer.Core.Model;
using DbExplorer.Core.Plans;
using DbExplorer.Core.Scripting;
using Microsoft.Data.Sqlite;

namespace DbExplorer.Core.Tests;

/// <summary>The row limit of a plain SELECT reaches the server (LIMIT / TOP) on a real SQLite file.</summary>
public class ScriptRunnerRowLimitTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"dbx-rowlimit-{Guid.NewGuid():N}.db");
    private readonly SqliteConnection _sqlite;
    private readonly TextRecordingConnection _conn;

    public ScriptRunnerRowLimitTests()
    {
        _sqlite = new SqliteConnection($"Data Source={_file};Pooling=False");
        _sqlite.Open();
        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = "CREATE TABLE t (id INTEGER PRIMARY KEY, name TEXT);"
                + "WITH RECURSIVE c(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM c WHERE n < 50) INSERT INTO t SELECT n, 'row ' || n FROM c;";
            cmd.ExecuteNonQuery();
        }
        _conn = new TextRecordingConnection(_sqlite);
    }

    public void Dispose()
    {
        _sqlite.Dispose();
        try { File.Delete(_file); } catch (IOException) { }
    }

    private async Task<List<StatementResult>> RunAsync(string script, ScriptOptions o)
    {
        var results = new List<StatementResult>();
        await foreach (var r in ScriptRunner.RunAsync(_conn, ScriptSplitter.Split(script, DbKind.Sqlite), o, CancellationToken.None))
            results.Add(r);
        return results;
    }

    [Fact]
    public async Task PlainSelect_SendsTheLimitPlusOne_AndStillSaysTruncated()
    {
        var r = Assert.Single(await RunAsync("SELECT id FROM t ORDER BY id", new ScriptOptions(MaxRows: 10, Kind: DbKind.Sqlite)));

        Assert.Null(r.Error);
        var set = Assert.Single(r.Sets);
        Assert.Equal(10, set.Rows.Count);
        Assert.True(set.Truncated);
        Assert.False(r.AbortedAtLimit);   // the server stopped by itself: nothing was cancelled
        Assert.Equal("SELECT id FROM t ORDER BY id LIMIT 11", Assert.Single(_conn.Texts));
        Assert.Equal("SELECT id FROM t ORDER BY id", r.Statement.Text);
    }

    [Fact]
    public async Task PlainSelect_UnderTheLimit_IsNotTruncated()
    {
        var r = Assert.Single(await RunAsync("SELECT id FROM t WHERE id <= 10", new ScriptOptions(MaxRows: 10, Kind: DbKind.Sqlite)));

        Assert.Equal(10, r.Sets[0].Rows.Count);
        Assert.False(r.Sets[0].Truncated);
    }

    [Fact]
    public async Task NotEligible_IsSentAsWritten_AndAbortedAtTheLimit()
    {
        const string sql = "SELECT id FROM t UNION ALL SELECT id FROM t";
        var r = Assert.Single(await RunAsync(sql, new ScriptOptions(MaxRows: 10, Kind: DbKind.Sqlite)));

        Assert.Equal(10, r.Sets[0].Rows.Count);
        Assert.True(r.Sets[0].Truncated);
        Assert.True(r.AbortedAtLimit);
        Assert.Equal(sql, Assert.Single(_conn.Texts));
    }

    [Fact]
    public async Task PlanRequested_SendsTheUsersOwnQuery()
    {
        var results = await RunAsync("SELECT id FROM t", new ScriptOptions(MaxRows: 10, Kind: DbKind.Sqlite, Plan: PlanMode.Estimated));

        Assert.Null(Assert.Single(results).Error);
        Assert.DoesNotContain(_conn.Texts, t => t.Contains("LIMIT", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Batch_IsSentUnchanged()
    {
        var batch = new ScriptStatement("SELECT id FROM t", 0, 16, IsBatch: true);
        var results = new List<StatementResult>();
        await foreach (var r in ScriptRunner.RunAsync(_conn, [batch], new ScriptOptions(MaxRows: 10, Kind: DbKind.Sqlite), CancellationToken.None))
            results.Add(r);

        Assert.Equal("SELECT id FROM t", Assert.Single(_conn.Texts));
        Assert.True(Assert.Single(results).Sets[0].Truncated);
    }

    [Fact]
    public async Task NoMaxRows_IsSentUnchanged()
    {
        await RunAsync("SELECT id FROM t", new ScriptOptions(MaxRows: int.MaxValue, Kind: DbKind.Sqlite));

        Assert.Equal("SELECT id FROM t", Assert.Single(_conn.Texts));
    }

    [Fact]
    public async Task ErrorOfARewrittenStatement_PointsIntoTheOriginalText()
    {
        var r = Assert.Single(await RunAsync("SELECT nope FROM t", new ScriptOptions(MaxRows: 10, Kind: DbKind.Sqlite)));

        Assert.NotNull(r.Error);
        Assert.Equal("SELECT nope FROM t LIMIT 11", Assert.Single(_conn.Texts));
        Assert.Equal(new Drivers.ErrorSpan(7, 4), r.ErrorAt);
    }
}

/// <summary>Wraps a real connection and records the text of every command it runs.</summary>
internal sealed class TextRecordingConnection(DbConnection inner) : DbConnection
{
    private readonly List<string> _texts = [];

    public List<string> Texts { get { lock (_texts) return [.. _texts]; } }
    internal void Record(string text) { lock (_texts) _texts.Add(text); }

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string ConnectionString { get => inner.ConnectionString; set => inner.ConnectionString = value; }
    public override string Database => inner.Database;
    public override string DataSource => inner.DataSource;
    public override string ServerVersion => inner.ServerVersion;
    public override ConnectionState State => inner.State;
    public override void ChangeDatabase(string databaseName) => inner.ChangeDatabase(databaseName);
    public override void Close() => inner.Close();
    public override void Open() => inner.Open();
    protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => inner.BeginTransaction(isolationLevel);
    protected override DbCommand CreateDbCommand() => new Cmd(inner.CreateCommand(), this);

    private sealed class Cmd(DbCommand inner, TextRecordingConnection connection) : DbCommand
    {
        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string CommandText { get => inner.CommandText; set => inner.CommandText = value; }
        public override int CommandTimeout { get => inner.CommandTimeout; set => inner.CommandTimeout = value; }
        public override CommandType CommandType { get => inner.CommandType; set => inner.CommandType = value; }
        protected override DbConnection? DbConnection { get => connection; set { } }
        protected override DbParameterCollection DbParameterCollection => inner.Parameters;
        protected override DbTransaction? DbTransaction { get => inner.Transaction; set => inner.Transaction = value; }
        public override bool DesignTimeVisible { get => inner.DesignTimeVisible; set => inner.DesignTimeVisible = value; }
        public override UpdateRowSource UpdatedRowSource { get => inner.UpdatedRowSource; set => inner.UpdatedRowSource = value; }
        public override void Cancel() => inner.Cancel();
        public override void Prepare() => inner.Prepare();
        protected override DbParameter CreateDbParameter() => inner.CreateParameter();
        public override int ExecuteNonQuery() { connection.Record(inner.CommandText); return inner.ExecuteNonQuery(); }
        public override object? ExecuteScalar() { connection.Record(inner.CommandText); return inner.ExecuteScalar(); }
        protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
        {
            connection.Record(inner.CommandText);
            return inner.ExecuteReader(behavior);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
