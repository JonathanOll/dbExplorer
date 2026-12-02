namespace DbExplorer.Core.Model;

/// <summary>The name of an engine as the user reads it.</summary>
public static class DbKindNames
{
    /// <summary>"PostgreSQL", "SQL Server", "SQLite", "MySQL / MariaDB", "Amazon DynamoDB".</summary>
    public static string Display(this DbKind kind) => kind switch
    {
        DbKind.Postgres => "PostgreSQL",
        DbKind.SqlServer => "SQL Server",
        DbKind.Sqlite => "SQLite",
        DbKind.MySql => "MySQL / MariaDB",
        DbKind.DynamoDb => "Amazon DynamoDB",
        _ => throw DbKinds.NotRelational(kind),
    };
}
