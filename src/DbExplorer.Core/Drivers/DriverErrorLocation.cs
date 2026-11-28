using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace DbExplorer.Core.Drivers;

// Each engine says where a statement failed in its own way: the readings live in ErrorLocation, the drivers pick theirs.

public sealed partial class SqlServerDriver
{
    public ErrorSpan? TryLocateError(Exception error, string statementText) => error is SqlException e
        ? ErrorLocation.SqlServer(statementText, e.Errors.Cast<SqlError>().Where(x => x.Class > 10).Select(x => (x.Message, x.LineNumber)))
        : null;
}

public sealed partial class PostgresDriver
{
    public ErrorSpan? TryLocateError(Exception error, string statementText) => error is PostgresException e
        ? ErrorLocation.Postgres(statementText, e.Position, e.InternalPosition, e.InternalQuery)
        : null;
}

public sealed partial class MySqlDriver
{
    public ErrorSpan? TryLocateError(Exception error, string statementText) =>
        error is MySqlException e ? ErrorLocation.MySql(statementText, e.Message) : null;
}

public sealed partial class SqliteDriver
{
    public ErrorSpan? TryLocateError(Exception error, string statementText) =>
        error is SqliteException e ? ErrorLocation.Sqlite(statementText, e.Message) : null;
}
