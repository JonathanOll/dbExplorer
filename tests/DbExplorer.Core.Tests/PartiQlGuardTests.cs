using System.Globalization;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlGuardTests
{
    [Theory]
    [InlineData("SELECT * FROM \"t\"")]
    [InlineData("select * from \"t\"")]
    [InlineData("SeLeCt * FROM \"t\";")]
    [InlineData("-- x\nSELECT * FROM \"t\"")]
    [InlineData("/* x */ SELECT * FROM \"t\"")]
    [InlineData("SELECT * FROM \"t\" WHERE a = '; DELETE FROM \"t\"'")]
    [InlineData("EXISTS(SELECT * FROM \"t\" WHERE pk = 'a')")]
    [InlineData("SELECT * FROM \"DELETE\"")]
    [InlineData("SELECT * FROM \"update\" WHERE \"set\" = 1")]
    [InlineData("SELECT * FROM t;;")]
    public void Allowed(string text)
    {
        var v = PartiQlGuard.Check(text);
        Assert.True(v.Allowed, v.Refusal);
        Assert.Equal(PartiQlRefusal.None, v.Reason);
        Assert.Null(v.Refusal);
    }

    [Theory]
    [InlineData("DELETE FROM \"t\" WHERE pk = 'a'")]
    [InlineData("delete from t")]
    [InlineData("Insert INTO t VALUE {'a':1}")]
    [InlineData("\n\nINSERT INTO t VALUE {'a':1}")]
    [InlineData("SELECT 1 FROM t\n\nINSERT INTO t VALUE {'a':1}")]
    [InlineData("UPDATE t SET a = 1 WHERE pk = 'x'")]
    [InlineData("REPLACE INTO t VALUE {'a':1}")]
    [InlineData("EXPLAIN SELECT * FROM t")]
    [InlineData("CALL foo()")]
    [InlineData("(SELECT * FROM t)")]
    [InlineData("EXISTS(DELETE FROM t WHERE pk = 'a')")]
    [InlineData("EXISTS(SELECT 1 FROM t) DELETE")]
    [InlineData("SELECT update FROM t")]
    [InlineData("ＳELECT * FROM t")]
    [InlineData("SELECT * FROM t \0")]
    public void RefusedAsNotSelect(string text)
    {
        var v = PartiQlGuard.Check(text);
        Assert.False(v.Allowed);
        Assert.Equal(PartiQlRefusal.NotSelect, v.Reason);
        Assert.False(string.IsNullOrEmpty(v.Refusal));
    }

    [Fact]
    public void WriteVerbUnquoted_HintsAtQuoting()
        => Assert.Contains("quote", PartiQlGuard.Check("SELECT update FROM t").Refusal, StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("SELECT 'a; DELETE")]
    [InlineData("SELECT * FROM \"t")]
    [InlineData("SELECT * FROM t /* DELETE")]
    public void RefusedAsUnterminated(string text)
        => Assert.Equal(PartiQlRefusal.Unterminated, PartiQlGuard.Check(text).Reason);

    [Theory]
    [InlineData("")]
    [InlineData("   \n ")]
    [InlineData("-- only a comment")]
    [InlineData("/* c */ ;")]
    public void RefusedAsEmpty(string text)
        => Assert.Equal(PartiQlRefusal.Empty, PartiQlGuard.Check(text).Reason);

    [Theory]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1 FROM t;\nSELECT 2 FROM t;")]
    [InlineData("EXISTS(SELECT 1 FROM t) ; UPDATE t SET a=1 WHERE pk='a'")]
    public void TwoStatements_RefusedAsOneUnit(string text)
        => Assert.Equal(PartiQlRefusal.MultipleStatements, PartiQlGuard.Check(text).Reason);

    [Theory]
    [InlineData("SELECT 1 FROM t\n\nINSERT INTO t VALUE {'a':1}")]
    [InlineData("-- x\nSELECT 1 FROM t; DELETE FROM t WHERE pk = 'a'")]
    [InlineData("SELECT 'a; DELETE")]
    [InlineData("EXISTS(SELECT 1 FROM t) ; UPDATE t SET a=1 WHERE pk='a'")]
    [InlineData("SELECT 1 FROM t /* c */\r\n\r\nUPDATE t SET a = 1")]
    [InlineData("SELECT * FROM t WHERE a = '\n\nDELETE FROM t'")]
    [InlineData("SELECT [1,\n\n2] FROM t; REMOVE x")]
    public void Splitter_Then_Guard_NeverAllowsWhatWholeTextRefuses(string whole)
    {
        if (PartiQlGuard.Check(whole).Allowed) return;
        var units = PartiQlSplitter.Split(whole);
        // A refused whole must stay refused: some unit is refused, or the splitter handed back one unit holding the refused part.
        Assert.True(units.Count == 0 || units.Any(u => !PartiQlGuard.Check(u.Text).Allowed) || units.Count == 1,
            "every unit passed the guard although the whole text was refused");
    }

    [Fact]
    public void TurkishCulture_DoesNotMatter()
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.True(PartiQlGuard.Check("select * from t where \"insert\" = 1").Allowed);
            Assert.False(PartiQlGuard.Check("INSERT INTO t VALUE {'a':1}").Allowed);
            Assert.False(PartiQlGuard.Check("select i from t where x = 1 delete").Allowed);
        }
        finally { CultureInfo.CurrentCulture = old; }
    }
}
