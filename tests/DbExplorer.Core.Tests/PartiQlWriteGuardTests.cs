using DbExplorer.Core.Documents;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlWriteGuardTests
{
    private static TableDescription Make(string name, params KeyAttribute[] keys) =>
        new(name, keys, [], "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");

    private static readonly TableDescription Composite = Make("t",
        new KeyAttribute("pk", "S", KeyRole.Partition), new KeyAttribute("sk", "N", KeyRole.Sort));

    private static readonly TableDescription Simple = Make("t", new KeyAttribute("pk", "S", KeyRole.Partition));

    private static PartiQlWriteVerdict Check(string sql, TableDescription? table, bool allow = true) =>
        PartiQlWriteGuard.Check(sql, table, allow);

    [Theory]
    [InlineData("SELECT * FROM t", PartiQlStatementKind.Select)]
    [InlineData("select * from t", PartiQlStatementKind.Select)]
    [InlineData("EXISTS(SELECT * FROM t WHERE pk = 'a')", PartiQlStatementKind.Select)]
    [InlineData("  exists ( select 1 from t )", PartiQlStatementKind.Select)]
    [InlineData("/* x */ delete from \"t\" where pk = 'a'", PartiQlStatementKind.Delete)]
    [InlineData("-- c\nUPDATE t SET a = 1 WHERE pk = 'a'", PartiQlStatementKind.Update)]
    [InlineData("insert into t value {'pk': 'a'}", PartiQlStatementKind.Insert)]
    [InlineData("REPLACE INTO t VALUE {'pk': 'a'}", PartiQlStatementKind.Unsupported)]
    [InlineData("UPSERT INTO t VALUE {'pk': 'a'}", PartiQlStatementKind.Unsupported)]
    [InlineData("EXISTS(DELETE FROM t WHERE pk = 'a')", PartiQlStatementKind.Unsupported)]
    [InlineData("EXISTS", PartiQlStatementKind.Unsupported)]
    [InlineData("(SELECT 1)", PartiQlStatementKind.Unsupported)]
    [InlineData("SELECT 'unterminated", PartiQlStatementKind.Unsupported)]
    [InlineData("/* open DELETE FROM t", PartiQlStatementKind.Unsupported)]
    [InlineData("", PartiQlStatementKind.Unsupported)]
    [InlineData("   ", PartiQlStatementKind.Unsupported)]
    [InlineData("\"DELETE\" FROM t", PartiQlStatementKind.Unsupported)]
    [InlineData("SELECT \"DELETE\" FROM t", PartiQlStatementKind.Select)]
    public void Classify_UsesFirstTokenOnly(string sql, PartiQlStatementKind expected) =>
        Assert.Equal(expected, PartiQlGuard.Classify(sql));

    [Fact]
    public void Classify_Null_IsUnsupported() => Assert.Equal(PartiQlStatementKind.Unsupported, PartiQlGuard.Classify(null!));

    [Theory]
    [InlineData("UPDATE \"t\" SET a = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE sk = 1 AND pk = 'a'")]
    [InlineData("UPDATE t SET a = 1 WHERE 1 = sk AND 'a' = pk;")]
    [InlineData("UPDATE t SET a = 1 WHERE t.pk = 'a' AND t.sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1 AND status = 'x'")]
    [InlineData("UPDATE t SET a = 1, b = 'x,y' REMOVE c WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a.b = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = list_append(a, [1, 2]) WHERE pk = 'a' AND sk = -5")]
    [InlineData("UPDATE t REMOVE a WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 'WHERE pk = 1' WHERE pk = 'a' AND sk = 1")]
    [InlineData("update t set \"my col\" = 1 where \"pk\" = 'a' and \"sk\" = 1")]
    public void Update_FullKey_Allowed(string sql)
    {
        var v = Check(sql, Composite);
        Assert.True(v.Allowed, v.Refusal);
        Assert.Equal(PartiQlStatementKind.Update, v.Kind);
        Assert.Equal("t", v.Source?.Table);
    }

    [Theory]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a'")]                                       // sort key missing
    [InlineData("UPDATE t SET a = 1 WHERE sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' OR pk = 'b'")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1 OR sk = 2")]
    [InlineData("UPDATE t SET a = 1 WHERE pk IN ['a'] AND sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk > 3")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk >= 3")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk <> 3")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk BETWEEN 1 AND 5")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND begins_with(sk, '1')")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND NOT sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = pk")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk IS NULL")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk IS MISSING")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = null")]
    [InlineData("UPDATE t SET a = 1 WHERE PK = 'a' AND SK = 1")]                            // case: not the key
    [InlineData("UPDATE t SET a = 1 WHERE a = 'pk = 1' AND b = 'sk = 2'")]                  // key names only inside strings
    [InlineData("UPDATE t SET a = 1 WHERE a = 1 /* pk = 'a' AND sk = 1 */")]                // only in a comment
    [InlineData("UPDATE t SET a = 1 WHERE a = 1 -- pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk.x = 'a' AND sk = 1")]                          // nested path
    [InlineData("UPDATE t SET a = 1 WHERE (pk = 'a') AND sk = 1")]                          // conservative
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND")]
    [InlineData("UPDATE t SET a = 1 WHERE")]
    [InlineData("UPDATE t SET a = 1")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1 RETURNING ALL OLD *")]
    public void Update_NotFullKey_Refused(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.NotNull(v.Refusal);
        Assert.NotEqual(PartiQlStatementKind.Select, v.Kind);
    }

    [Fact]
    public void Update_WithoutWhere_SaysFullKey() =>
        Assert.Equal("UPDATE and DELETE need the full primary key in WHERE (pk = ... AND sk = ...).",
            Check("UPDATE t SET a = 1", Composite).Refusal);

    [Theory]
    [InlineData("UPDATE t SET pk = 'b' WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET \"pk\" = 'b' WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t REMOVE pk WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 1, sk = 2 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 1 REMOVE sk WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET pk[0] = 'b' WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET t.pk = 'b' WHERE pk = 'a' AND sk = 1")]
    public void Update_KeyAttributeChange_Refused(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.Equal("a key attribute cannot be changed by UPDATE.", v.Refusal);
    }

    [Theory]
    [InlineData("UPDATE t WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = 1, WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET 5 = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE SET a = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET a = (1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("UPDATE t SET")]
    [InlineData("UPDATE")]
    public void Update_BadShape_Refused(string sql) => Assert.False(Check(sql, Composite).Allowed);

    [Theory]
    [InlineData("DELETE FROM \"t\" WHERE pk = 'a'")]
    [InlineData("delete from t where pk = 'a';")]
    [InlineData("DELETE FROM t AS x WHERE x.pk = 'a'")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND status = 'x'")]
    public void Delete_FullKey_NoSortKey_Allowed(string sql)
    {
        var v = Check(sql, Simple);
        Assert.True(v.Allowed, v.Refusal);
        Assert.Equal(PartiQlStatementKind.Delete, v.Kind);
    }

    [Fact]
    public void Delete_PartialKey_RefusedWhenSortKeyExists()
    {
        Assert.True(Check("DELETE FROM \"t\" WHERE pk = 'a'", Simple).Allowed);
        Assert.False(Check("DELETE FROM \"t\" WHERE pk = 'a'", Composite).Allowed);
        Assert.True(Check("DELETE FROM \"t\" WHERE pk = 'a' AND sk = 3", Composite).Allowed);
    }

    [Theory]
    [InlineData("DELETE FROM t")]
    [InlineData("DELETE FROM t WHERE")]
    [InlineData("DELETE FROM t WHERE pk = 'a' OR pk = 'b'")]
    [InlineData("DELETE FROM t WHERE pk IN ['a', 'b']")]
    [InlineData("DELETE FROM t WHERE pk > 'a'")]
    [InlineData("DELETE FROM t WHERE x = 1 AND y = 2")]
    [InlineData("DELETE FROM t WHERE pk = 'a' RETURNING ALL OLD *")]
    [InlineData("DELETE t WHERE pk = 'a'")]
    [InlineData("DELETE FROM WHERE pk = 'a'")]
    [InlineData("DELETE")]
    [InlineData("DELETE FROM t WHERE pk = 'a' RETURNING")]
    public void Delete_Refused(string sql) => Assert.False(Check(sql, Simple).Allowed);

    [Fact]
    public void Returning_IsRefusedAsNotSupported()
    {
        var v = Check("DELETE FROM t WHERE pk = 'a' RETURNING ALL OLD *", Simple);
        Assert.Contains("not supported", v.Refusal);
        v = Check("UPDATE t SET a = 1 WHERE pk = 'a' RETURNING ALL NEW *", Simple);
        Assert.Contains("not supported", v.Refusal);
    }

    [Fact]
    public void Delete_KeyWordInsideQuotedName_StillAKeyedDelete()
    {
        var table = Make("t", new KeyAttribute("DELETE", "S", KeyRole.Partition));
        Assert.True(Check("DELETE FROM t WHERE \"DELETE\" = 'a'", table).Allowed);
        Assert.False(Check("DELETE FROM t WHERE \"delete\" = 'a'", table).Allowed);
    }

    [Theory]
    [InlineData("INSERT INTO \"t\" VALUE {'pk': 'a'}")]
    [InlineData("insert into t value {'pk': 'a', 'n': [1, {'x': 'VALUE'}], 'm': {'k': 2}};")]
    [InlineData("INSERT INTO t VALUE {}")]
    [InlineData("INSERT INTO t VALUE {'a': 'INSERT INTO'}")]
    public void Insert_Shape_Allowed(string sql)
    {
        var v = Check(sql, Composite);
        Assert.True(v.Allowed, v.Refusal);
        Assert.Equal(PartiQlStatementKind.Insert, v.Kind);
        Assert.Equal("t", v.Source?.Table);
    }

    [Fact]
    public void Insert_NeedsNoDescription() => Assert.True(Check("INSERT INTO t VALUE {'pk': 'a'}", null).Allowed);

    [Theory]
    [InlineData("INSERT INTO \"t\" VALUES ('a', 1)")]
    [InlineData("INSERT INTO \"t\" VALUE 5")]
    [InlineData("INSERT INTO \"t\" VALUE 'x'")]
    [InlineData("INSERT INTO \"t\" VALUE [1]")]
    [InlineData("INSERT INTO t VALUE {'a': 1")]
    [InlineData("INSERT INTO t VALUE {'a': 1]")]
    [InlineData("INSERT INTO t VALUE {'a': 1} {'b': 2}")]
    [InlineData("INSERT INTO t VALUE {'a': 1} VALUE {'b': 2}")]
    [InlineData("INSERT INTO t VALUE {'a': 1} RETURNING ALL NEW *")]
    [InlineData("INSERT INTO t VALUE {'a': 1}}")]
    [InlineData("INSERT INTO t VALUE {'a': 1} ON CONFLICT DO NOTHING")]
    [InlineData("INSERT INTO t")]
    [InlineData("INSERT t VALUE {'a': 1}")]
    [InlineData("INSERT INTO VALUE {'a': 1}")]
    [InlineData("INSERT INTO t SELECT * FROM u")]
    [InlineData("INSERT INTO a.b VALUE {'a': 1}")]
    [InlineData("INSERT")]
    public void Insert_BadShape_Refused(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.Equal(PartiQlStatementKind.Insert, v.Kind);
    }

    [Fact]
    public void Insert_Refusal_HasExactText() =>
        Assert.Equal("INSERT needs INSERT INTO \"table\" VALUE {...}.", Check("INSERT INTO \"t\" VALUES (1)", Composite).Refusal);

    [Fact]
    public void Insert_IntoInsideExists_IsUnsupported()
    {
        var v = Check("EXISTS(INSERT INTO t VALUE {'a': 1})", Composite);
        Assert.False(v.Allowed);
        Assert.Equal(PartiQlStatementKind.Unsupported, v.Kind);
    }

    [Theory]
    [InlineData("SELECT 1 FROM t; DELETE FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("SELECT 1 FROM t;DELETE FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1; DELETE FROM t WHERE pk = 'b' AND sk = 1")]
    [InlineData("INSERT INTO t VALUE {'a': 1}; INSERT INTO t VALUE {'a': 2}")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1; SELECT 1 FROM t")]
    public void MultipleStatements_Refused(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.Equal("run one statement at a time.", v.Refusal);
    }

    [Theory]
    [InlineData("SELECT 'abc")]
    [InlineData("DELETE FROM t WHERE pk = 'a")]
    [InlineData("DELETE FROM \"t WHERE pk = 'a'")]
    [InlineData("DELETE FROM t WHERE pk = 'a' /* AND sk = 1")]
    [InlineData("INSERT INTO t VALUE {'a': 'x}")]
    public void Unterminated_Refused(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.Equal("unterminated string or quoted name.", v.Refusal);
    }

    [Theory]
    [InlineData("REPLACE INTO t VALUE {'pk': 'a'}")]
    [InlineData("UPSERT INTO t VALUE {'pk': 'a'}")]
    [InlineData("REMOVE a FROM t")]
    [InlineData("DROP TABLE t")]
    [InlineData("CREATE TABLE t")]
    [InlineData("EXISTS(DELETE FROM t WHERE pk = 'a' AND sk = 1)")]
    [InlineData("WITH x AS (SELECT 1) DELETE FROM t WHERE pk = 'a' AND sk = 1")]
    public void Unsupported_Refused_WithExactText(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.Equal(PartiQlStatementKind.Unsupported, v.Kind);
        Assert.Equal("this statement is not supported for DynamoDB (INSERT, UPDATE, DELETE and SELECT run).", v.Refusal);
    }

    [Fact]
    public void Parameters_Refused()
    {
        Assert.Equal("parameters (?) are not supported yet.", Check("DELETE FROM t WHERE pk = ? AND sk = ?", Composite).Refusal);
        Assert.Equal("parameters (?) are not supported yet.", Check("INSERT INTO t VALUE {'a': ?}", Composite).Refusal);
        Assert.Equal("parameters (?) are not supported yet.", Check("SELECT * FROM t WHERE pk = ?", Composite).Refusal);
    }

    [Theory]
    [InlineData("INSERT INTO t VALUE {'pk': 'a'}")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("REPLACE INTO t VALUE {'pk': 'a'}")]
    [InlineData("UPSERT INTO t VALUE {'pk': 'a'}")]
    [InlineData("REMOVE a FROM t")]
    public void ReadOnly_RefusesEveryWriteKind_WithExistingText(string sql)
    {
        var v = Check(sql, Composite, allow: false);
        Assert.False(v.Allowed);
        Assert.Equal("this connection is read-only, only SELECT and EXISTS statements run.", v.Refusal);
    }

    [Fact]
    public void ReadOnly_StillRunsSelect()
    {
        var v = Check("SELECT * FROM t WHERE pk = 'a'", Composite, allow: false);
        Assert.True(v.Allowed);
        Assert.Equal(PartiQlStatementKind.Select, v.Kind);
        Assert.Equal("t", v.Source?.Table);
    }

    [Theory]
    [InlineData("SELECT * FROM t WHERE pk = 'a'")]
    [InlineData("SELECT \"DELETE\" FROM t")]
    [InlineData("EXISTS(SELECT 1 FROM t WHERE pk = 'a')")]
    public void Select_Allowed_AndStaysSelect(string sql)
    {
        var v = Check(sql, null);
        Assert.True(v.Allowed, v.Refusal);
        Assert.Equal(PartiQlStatementKind.Select, v.Kind);
    }

    [Theory]
    [InlineData("SELECT * FROM t WHERE x = 1 DELETE")]
    [InlineData("SELECT * FROM t WHERE pk = 'a' AND SET = 1")]
    public void Select_WithWriteWord_StillRefused(string sql)
    {
        var v = Check(sql, Composite);
        Assert.False(v.Allowed);
        Assert.StartsWith("this text is not a SELECT or EXISTS statement.", v.Refusal);
    }

    [Fact]
    public void Writes_NeedADescription_ExceptInsert()
    {
        Assert.False(Check("DELETE FROM t WHERE pk = 'a'", null).Allowed);
        Assert.False(Check("UPDATE t SET a = 1 WHERE pk = 'a'", null).Allowed);
    }

    [Fact]
    public void Description_OfAnotherTable_Refused()
    {
        var other = Make("u", new KeyAttribute("pk", "S", KeyRole.Partition));
        Assert.False(Check("DELETE FROM t WHERE pk = 'a'", other).Allowed);
        Assert.False(Check("UPDATE t SET a = 1 WHERE pk = 'a'", other).Allowed);
        Assert.False(Check("INSERT INTO t VALUE {'pk': 'a'}", other).Allowed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(";")]
    [InlineData("  ;; ")]
    [InlineData("-- only a comment")]
    public void Empty_Refused(string sql) => Assert.False(Check(sql, Composite).Allowed);

    [Fact]
    public void Null_AndNul_Refused()
    {
        Assert.False(Check(null!, Composite).Allowed);
        Assert.False(Check("DELETE FROM t WHERE pk = 'a' AND sk = 1\0", Composite).Allowed);
    }

    [Fact]
    public void TurkishCulture_DoesNotMatter()
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.True(Check("delete from t where pk = 'a' and sk = 1", Composite).Allowed);
            Assert.Equal(PartiQlStatementKind.Insert, PartiQlGuard.Classify("insert into t value {}"));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Theory]
    [InlineData("SELECT * FROM t; DELETE FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1; UPDATE t SET a = 1 WHERE pk = 'a'")]
    [InlineData("SELECT 1 FROM t /* c */\r\n\r\nUPDATE t SET a = 1 WHERE pk = 'a' AND sk = 1")]
    [InlineData("SELECT * FROM t WHERE a = '\n\nDELETE FROM t'")]
    [InlineData("INSERT INTO t VALUE {'a': 1};\n\nDELETE FROM t WHERE pk = 'a' AND sk = 1")]
    [InlineData("DELETE FROM t WHERE pk = 'a' AND sk = 1 ; ; REMOVE x")]
    [InlineData("SELECT [1,\n\n2] FROM t; REMOVE x")]
    public void Splitter_Then_WriteGuard_NeverAllowsMultiStatementWhole(string whole)
    {
        var units = PartiQlSplitter.Split(whole);
        // Several statements in one text are never one allowed statement: the splitter runs them one by one, each judged alone.
        if (units.Count > 1) Assert.False(Check(whole, Composite).Allowed, "a multi-statement text was allowed as a whole");
        foreach (var u in units)
        {
            var v = Check(u.Text, Composite);
            if (v.Allowed && v.Kind != PartiQlStatementKind.Select && v.Kind != PartiQlStatementKind.Insert)
                Assert.Equal(KeyVerdict.FullKey, PartiQlKeyAnalyzer.IsFullKey(u.Text, Composite).Verdict);
        }
    }
}
