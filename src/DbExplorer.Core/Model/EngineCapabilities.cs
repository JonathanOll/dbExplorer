namespace DbExplorer.Core.Model;

/// <summary>The data model of an engine: tables and SQL, or documents without a SQL dialect.</summary>
public enum EngineFamily { Relational, Document }

/// <summary>
/// What the app offers for an engine. The UI branches on these flags, never on a <see cref="DbKind"/>. For a relational kind a
/// <c>true</c> flag means the feature exists; the <c>IDbDriver</c> flags (<c>HasSchemas</c>, <c>SupportsStatistics</c>,
/// <c>SupportsActualPlan</c>) still refine it.
/// </summary>
// HasItemEditing: item-level editing of a document engine (not the relational grid's own staged edit; false for every relational kind).
public sealed record EngineCapabilities(
    EngineFamily Family,
    bool HasSqlScripts,
    bool HasPartiQl,
    bool HasPlans,
    bool HasStatistics,
    bool HasDiagrams,
    bool HasGroups,
    bool HasSqlExport,
    bool HasSchemaCompare,
    bool HasUpgrade,
    bool HasDataSearch,
    bool HasTableTabs,
    bool HasItemEditing,
    bool ExactCount,
    bool OffsetPaging,
    bool HasNetworkEndpoint,
    int? DefaultPort,
    bool ReadOnlyByDefault)
{
    public bool IsDocument => Family == EngineFamily.Document;

    private static readonly EngineCapabilities Postgres = Relational(statistics: false, upgrade: false, network: true, port: 5432);
    private static readonly EngineCapabilities SqlServer = Relational(statistics: true, upgrade: true, network: true, port: 1433);
    private static readonly EngineCapabilities Sqlite = Relational(statistics: false, upgrade: false, network: false, port: null);
    private static readonly EngineCapabilities MySql = Relational(statistics: false, upgrade: false, network: true, port: 3306);

    // A document engine has no relational feature; it is read-only until the user opts in to writes. Its tables open in the
    // item browser (HasTableTabs), not in the relational table tab.
    private static readonly EngineCapabilities DynamoDb = new(
        EngineFamily.Document, HasSqlScripts: false, HasPartiQl: true, HasPlans: false, HasStatistics: false, HasDiagrams: false, HasGroups: false,
        HasSqlExport: false, HasSchemaCompare: false, HasUpgrade: false, HasDataSearch: false,
        HasTableTabs: true, HasItemEditing: false, ExactCount: false,
        OffsetPaging: false, HasNetworkEndpoint: false, DefaultPort: null, ReadOnlyByDefault: true);

    public static EngineCapabilities For(DbKind kind) => kind switch
    {
        DbKind.Postgres => Postgres,
        DbKind.SqlServer => SqlServer,
        DbKind.Sqlite => Sqlite,
        DbKind.MySql => MySql,
        DbKind.DynamoDb => DynamoDb,
        _ => throw new NotSupportedException($"No capabilities for {kind}."),
    };

    private static EngineCapabilities Relational(bool statistics, bool upgrade, bool network, int? port) => new(
        EngineFamily.Relational, HasSqlScripts: true, HasPartiQl: false, HasPlans: true, HasStatistics: statistics, HasDiagrams: true, HasGroups: true,
        HasSqlExport: true, HasSchemaCompare: true, HasUpgrade: upgrade, HasDataSearch: true,
        HasTableTabs: true, HasItemEditing: false, ExactCount: true,
        OffsetPaging: true, HasNetworkEndpoint: network, DefaultPort: port, ReadOnlyByDefault: false);
}
