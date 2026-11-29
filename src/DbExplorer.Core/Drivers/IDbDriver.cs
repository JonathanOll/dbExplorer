using System.Data.Common;
using DbExplorer.Core.Config;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Drivers;

/// <summary>Hides dialect differences between database engines.</summary>
public interface IDbDriver
{
    DbKind Kind { get; }

    /// <summary>Prefix of command parameter names (e.g. "@").</summary>
    string ParamPrefix { get; }

    /// <summary>
    /// Adds the values of the statement's <paramref name="parameters"/> (<see cref="Scripting.ScriptParameters.Find"/>) to
    /// <paramref name="command"/> as real parameters, <paramref name="values"/> in the same order, and returns the text to
    /// send: rewritten when the provider binds another form than the one written.
    /// </summary>
    string BindParameters(DbCommand command, string sql, IReadOnlyList<Scripting.ScriptParameter> parameters, IReadOnlyList<object> values) =>
        ParameterBinding.Named(command, sql, parameters, values);

    /// <summary>Quotes a single identifier, escaping embedded quote characters.</summary>
    string Quote(string identifier);

    string QuoteTable(TableRef t);

    /// <summary>Expression casting an already-quoted column to text.</summary>
    string CastToText(string quotedColumn);

    /// <summary>
    /// Escapes LIKE wildcards in <paramref name="text"/>. The LIKE clause must declare <see cref="LikeEscapeClause"/>
    /// (a backslash for every engine but MySQL).
    /// </summary>
    string EscapeLike(string text);

    /// <summary>The LIKE clause that declares the escape character <see cref="EscapeLike"/> uses.</summary>
    string LikeEscapeClause => "ESCAPE '\\'";

    /// <summary>An INSERT of one row made of column defaults only.</summary>
    string InsertDefaultsSql(TableRef t) => $"INSERT INTO {QuoteTable(t)} DEFAULT VALUES";

    /// <summary>
    /// Wraps <paramref name="selectSql"/> with ordering and paging. <paramref name="orderBy"/> is the column
    /// list WITHOUT the ORDER BY keyword; the driver emits ORDER BY itself (always for SQL Server, only when
    /// <paramref name="orderBy"/> is non-empty for the other engines). Offset and limit are inlined as
    /// validated integers.
    /// </summary>
    string PageSql(string selectSql, string orderBy, int offset, int limit);

    /// <summary>Creates an unopened connection to the database described by <paramref name="cfg"/>.</summary>
    DbConnection CreateConnection(ConnectionConfig cfg, string? plainPassword);

    /// <summary>The server and port an SSH tunnel must forward to (as seen from the SSH server).</summary>
    (string Host, int Port) NetworkTarget(ConnectionConfig cfg) =>
        throw new NotSupportedException($"{Kind} connections cannot use an SSH tunnel.");

    /// <summary>
    /// Like <see cref="CreateConnection"/>, but through a tunnel listening on 127.0.0.1:<paramref name="localPort"/>.
    /// The server certificate is still checked against the configured host name.
    /// </summary>
    DbConnection CreateTunneledConnection(ConnectionConfig cfg, string? plainPassword, int localPort) =>
        throw new NotSupportedException($"{Kind} connections cannot use an SSH tunnel.");

    /// <summary>This driver, able to decrypt the secrets some connection settings hold (a private key passphrase).</summary>
    IDbDriver WithSecrets(ISecretProtector protector) => this;

    /// <summary>What went wrong, in plain words, when <paramref name="e"/> is a TLS failure; null for any other failure.</summary>
    string? DescribeTlsFailure(ConnectionConfig cfg, Exception e) => null;

    /// <summary>
    /// Where <paramref name="error"/>, raised by running <paramref name="statementText"/> as sent, points in that text (the
    /// token or the line the engine names); null when the engine says nothing usable.
    /// </summary>
    ErrorSpan? TryLocateError(Exception error, string statementText) => null;

    Task<IReadOnlyList<TableInfo>> LoadSchemaAsync(DbConnection c, CancellationToken ct);

    // ---- engine capabilities (the defaults describe an engine with schemas and no extras) ----

    /// <summary>True when tables sit under a schema level (false: tables hang directly under the database).</summary>
    bool HasSchemas => true;

    /// <summary>True when the engine reports per-statement I/O and time statistics (STATISTICS IO / TIME).</summary>
    bool SupportsStatistics => false;

    /// <summary>True when the engine can give the plan a statement really ran with.</summary>
    bool SupportsActualPlan => false;

    /// <summary>What running with the actual plan does on this engine, in plain words (a tooltip).</summary>
    string ActualPlanDescription =>
        "Run the statements and show the plan they ran with, with real row counts and times, next to the results";

    // ---- views and routines, read on demand (the defaults describe an engine that has none) ----

    /// <summary>True when the engine has stored procedures and functions.</summary>
    bool HasRoutines => false;

    Task<IReadOnlyList<RoutineInfo>> LoadRoutinesAsync(DbConnection c, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RoutineInfo>>([]);

    /// <summary>
    /// The source text of a view. Throws <see cref="DefinitionUnavailableException"/> when the database gives none.
    /// </summary>
    Task<string> LoadViewDefinitionAsync(DbConnection c, TableRef view, CancellationToken ct) =>
        throw new DefinitionUnavailableException($"The definition of {view} cannot be read on this engine.");

    /// <summary>As <see cref="LoadViewDefinitionAsync"/>, for a procedure or function.</summary>
    Task<string> LoadRoutineDefinitionAsync(DbConnection c, RoutineInfo routine, CancellationToken ct) =>
        throw new DefinitionUnavailableException($"The definition of {routine.Ref} cannot be read on this engine.");
}
