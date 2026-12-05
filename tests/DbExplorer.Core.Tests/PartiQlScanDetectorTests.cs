using DbExplorer.Core.Documents;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlScanDetectorTests
{
    private static readonly TableDescription Table = new(
        "T",
        [new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort)],
        [new IndexDescription("I", IndexKind.Global, [new KeyAttribute("gpk", "S", KeyRole.Partition)], "ALL", null, null)],
        "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");

    private static TableDescription DottedKey() => Table with { Keys = [new KeyAttribute("my.pk", "S", KeyRole.Partition)] };

    [Theory]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE \"pk\" = 'a'")]
    [InlineData("SELECT * FROM \"T\" t WHERE t.pk = ?")]
    [InlineData("SELECT * FROM \"T\" AS t WHERE t.pk = ?")]
    [InlineData("SELECT * FROM \"T\" WHERE \"T\".pk = 1")]
    [InlineData("SELECT * FROM \"T\" WHERE 'a' = pk")]
    [InlineData("SELECT * FROM \"T\" WHERE pk IN ['a','b']")]
    [InlineData("SELECT * FROM \"T\" WHERE pk IN ('a', 'b')")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 'a' AND sk > 3")]
    [InlineData("SELECT * FROM \"T\" WHERE sk > 3 AND pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE sk BETWEEN 1 AND 5 AND pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE (x = 1 OR y = 2) AND pk = 'a'")]
    [InlineData("SELECT * FROM T WHERE pk = 'a' ORDER BY sk")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 1E+125")]
    [InlineData("select * from \"T\" where pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 'a';")]
    [InlineData("EXISTS(SELECT * FROM \"T\" WHERE pk = 'a')")]
    public void Keyed(string sql) => Assert.Equal(ScanVerdict.Keyed, PartiQlScanDetector.Analyze(sql, Table));

    [Theory]
    [InlineData("SELECT * FROM \"T\"")]
    [InlineData("SELECT * FROM \"T\" WHERE sk = 3")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 'a' OR pk = 'b'")]
    [InlineData("SELECT * FROM \"T\" WHERE sk = 1 OR pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE NOT pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk <> 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk != 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk < 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk >= 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk BETWEEN 'a' AND 'b'")]
    [InlineData("SELECT * FROM \"T\" WHERE begins_with(pk, 'a')")]
    [InlineData("SELECT * FROM \"T\" WHERE contains(pk, 'a')")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = other")]
    [InlineData("SELECT * FROM \"T\" WHERE other = pk")]
    [InlineData("SELECT * FROM \"T\" WHERE pk IS NULL")]
    [InlineData("SELECT * FROM \"T\" WHERE pk IS MISSING")]
    [InlineData("SELECT * FROM \"T\" WHERE PK = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE (pk = 'a')")]
    [InlineData("SELECT * FROM \"T\" WHERE pk.x = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE x = 'pk = ''a'''")]
    [InlineData("SELECT * FROM \"T\" -- WHERE pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" /* WHERE pk = 'a' */")]
    [InlineData("SELECT * FROM \"T\" WHERE sk = 1 -- pk = 'a'")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 'a' OR")]
    public void Scan(string sql) => Assert.Equal(ScanVerdict.Scan, PartiQlScanDetector.Analyze(sql, Table));

    [Fact]
    public void DottedKeyName_QuotedIsKeyed_PathIsScan()
    {
        Assert.Equal(ScanVerdict.Keyed, PartiQlScanDetector.Analyze("SELECT * FROM \"T\" WHERE \"my.pk\" = 'a'", DottedKey()));
        Assert.Equal(ScanVerdict.Scan, PartiQlScanDetector.Analyze("SELECT * FROM \"T\" WHERE my.pk = 'a'", DottedKey()));
    }

    [Fact]
    public void Index_UsesTheIndexPartitionKey()
    {
        Assert.Equal(ScanVerdict.Keyed, PartiQlScanDetector.Analyze("SELECT * FROM \"T\".\"I\" WHERE gpk = 'x'", Table));
        Assert.Equal(ScanVerdict.Scan, PartiQlScanDetector.Analyze("SELECT * FROM \"T\".\"I\" WHERE pk = 'a'", Table));
        Assert.Equal(ScanVerdict.Unknown, PartiQlScanDetector.Analyze("SELECT * FROM \"T\".\"Nope\" WHERE pk = 'a'", Table));
    }

    [Fact]
    public void WithoutDescription_IsUnknown() =>
        Assert.Equal(ScanVerdict.Unknown, PartiQlScanDetector.Analyze("SELECT * FROM \"T\" WHERE pk = 'a'", null));

    [Theory]
    [InlineData("UPDATE \"T\" SET a = 1 WHERE pk = 'a'")]
    [InlineData("DELETE FROM \"T\" WHERE pk = 'a'")]
    [InlineData("")]
    public void NotASelect(string sql) => Assert.Equal(ScanVerdict.NotASelect, PartiQlScanDetector.Analyze(sql, Table));

    [Theory]
    [InlineData("SELECT")]
    [InlineData("SELECT * FROM")]
    [InlineData("SELECT * FROM \"T")]
    [InlineData("SELECT * FROM \"T\" WHERE pk = 'a")]
    [InlineData("SELECT * FROM (((")]
    [InlineData("SELECT * FROM \"T\" WHERE )))")]
    [InlineData("EXISTS(")]
    [InlineData("SELECT 1")]
    public void Malformed_NeverThrows_IsUnknownOrScan(string sql)
    {
        var v = PartiQlScanDetector.Analyze(sql, Table);
        Assert.NotEqual(ScanVerdict.Keyed, v);
        Assert.NotNull(PartiQlScanDetector.SourceOf(sql) ?? new PartiQlSource("", null));
    }

    [Theory]
    [InlineData("SELECT * FROM \"Orders\"", "Orders", null)]
    [InlineData("SELECT * FROM \"Orders\".\"GSI-1\" WHERE a = 1", "Orders", "GSI-1")]
    [InlineData("SELECT * FROM Orders o WHERE o.a = 1", "Orders", null)]
    [InlineData("SELECT * FROM Orders AS o", "Orders", null)]
    [InlineData("SELECT * FROM \"a\"\"b\"", "a\"b", null)]
    [InlineData("EXISTS(SELECT 1 FROM \"T\" WHERE pk = 'a')", "T", null)]
    [InlineData("SELECT 'FROM x' FROM \"T\"", "T", null)]
    [InlineData("SELECT * -- FROM x\n FROM \"T\"", "T", null)]
    public void SourceOf_FindsTableAndIndex(string sql, string table, string? index) =>
        Assert.Equal(new PartiQlSource(table, index), PartiQlScanDetector.SourceOf(sql));

    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("")]
    [InlineData("SELECT * FROM")]
    public void SourceOf_NoFrom_IsNull(string sql) => Assert.Null(PartiQlScanDetector.SourceOf(sql));
}
