using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>The tables a T-SQL statement names, whatever its shape.</summary>
public class TSqlTablesInTests
{
    private static string[] Tables(string sql) => SqlCompletion.TablesIn(sql, DbKind.SqlServer).ToArray();

    [Theory]
    [InlineData("SELECT * FROM dbo.Orders o WITH (NOLOCK) JOIN [dbo].[Order Details] d ON d.id = o.id", "Orders,Order Details")]
    [InlineData("SELECT * FROM srv.db.dbo.Orders o", "Orders")]
    [InlineData("SELECT * FROM db..Orders o", "Orders")]
    [InlineData("SELECT * FROM [a]]b].[c]]d]", "c]d")]
    [InlineData("SELECT * FROM Orders o, Customers c WHERE o.id = c.id", "Orders,Customers")]
    [InlineData("SELECT * FROM Orders o CROSS APPLY (SELECT TOP 1 * FROM Items i WHERE i.o = o.id) x", "Orders,Items")]
    [InlineData("UPDATE o SET a = 1 FROM Orders o JOIN Items i ON i.o = o.id", "o,Orders,Items")]
    [InlineData("DELETE o FROM Orders o WHERE o.a = 1", "Orders")]
    [InlineData("DELETE FROM Orders WHERE a = 1", "Orders")]
    [InlineData("INSERT INTO Orders (a, b) SELECT a, b FROM Staging", "Orders,Staging")]
    [InlineData("SELECT a INTO #t FROM Orders", "Orders")]
    [InlineData("MERGE INTO dbo.Tgt AS t USING dbo.Src AS s ON t.id = s.id WHEN MATCHED THEN UPDATE SET a = s.a;", "Tgt,Src")]
    [InlineData("MERGE dbo.Tgt t USING (SELECT * FROM Src) s ON t.id = s.id WHEN NOT MATCHED THEN INSERT (id) VALUES (s.id);", "Tgt,Src")]
    [InlineData("TRUNCATE TABLE dbo.Orders", "Orders")]
    [InlineData("WITH c AS (SELECT * FROM Orders) SELECT * FROM c JOIN Items i ON 1 = 1", "Orders,Items")]
    [InlineData("SELECT * FROM Orders FOR SYSTEM_TIME AS OF '2020-01-01' o", "Orders")]
    [InlineData("SELECT * FROM @tv t JOIN #tmp x ON 1 = 1 JOIN Orders o ON 1 = 1", "Orders")]
    [InlineData("SELECT * FROM OPENJSON(@j) WITH (a int) j JOIN Orders o ON 1 = 1", "Orders")]
    [InlineData("SELECT * FROM STRING_SPLIT('a,b', ',') s JOIN Orders o ON 1 = 1", "Orders")]
    [InlineData("SELECT * FROM dbo.fn(1) f JOIN Orders o ON 1 = 1", "Orders")]
    [InlineData("SELECT * FROM Orders PIVOT (SUM(a) FOR b IN ([x])) p", "Orders")]
    public void FindsTheNamedTables(string sql, string expected)
    {
        var found = Tables(sql);
        foreach (var name in expected.Split(','))
            Assert.Contains(name, found);
    }
}
