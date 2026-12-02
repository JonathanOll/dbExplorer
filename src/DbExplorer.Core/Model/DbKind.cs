namespace DbExplorer.Core.Model;

public enum DbKind
{
    Postgres,
    SqlServer,
    Sqlite,

    /// <summary>MySQL and MariaDB.</summary>
    MySql,

    /// <summary>Amazon DynamoDB: a document store with no SQL dialect (see <see cref="DbKinds.Relational"/>).</summary>
    DynamoDb,
}
