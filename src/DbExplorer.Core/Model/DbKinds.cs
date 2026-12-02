namespace DbExplorer.Core.Model;

/// <summary>Which <see cref="DbKind"/>s speak SQL, and the one refusal every SQL-only switch throws for the others.</summary>
public static class DbKinds
{
    /// <summary>The engines with a SQL dialect: every <see cref="DbKind"/> switch of the SQL code names exactly these.</summary>
    public static IReadOnlyList<DbKind> Relational { get; } = [DbKind.Postgres, DbKind.SqlServer, DbKind.Sqlite, DbKind.MySql];

    public static bool IsRelational(this DbKind kind) => kind is DbKind.Postgres or DbKind.SqlServer or DbKind.Sqlite or DbKind.MySql;

    /// <summary>
    /// What a switch on the dialect throws for a kind without one, instead of quietly serving it SQLite's rules. It never calls
    /// <see cref="DbKindNames.Display"/>, which is itself such a switch.
    /// </summary>
    public static NotSupportedException NotRelational(DbKind kind) =>
        new($"{kind} is not a relational engine: it has no SQL dialect.");
}
