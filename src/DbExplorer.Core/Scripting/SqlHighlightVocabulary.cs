using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>
/// The words <see cref="SqlHighlighter"/> colours, per engine: keywords, built-in types and built-in functions. Wider than the
/// completion lists (which it includes) but still deliberately incomplete: a word that is often a table or column name
/// (<c>name</c>, <c>value</c>, <c>public</c>, <c>user</c>...) is left uncoloured rather than shouting from every query.
/// </summary>
internal static class SqlHighlightVocabulary
{
    private static readonly string[] CommonKeywords =
    [
        "add", "after", "all", "alter", "and", "any", "as", "asc", "before", "begin", "between", "by", "cascade", "case", "check",
        "close", "collate", "column", "commit", "constraint", "create", "cross", "current", "current_date", "current_time",
        "current_timestamp", "cursor", "database", "default", "delete", "desc", "distinct", "drop", "each", "else", "end", "escape",
        "except", "exists", "explain", "fetch", "filter", "first", "following", "for", "foreign", "from", "full", "function", "grant",
        "group", "having", "if", "in", "index", "inner", "insert", "instead", "intersect", "into", "is", "join", "key", "last",
        "left", "like", "natural", "next", "not", "null", "nulls", "of", "on", "only", "open", "or", "order", "outer", "over",
        "partition", "preceding", "primary", "procedure", "range", "recursive", "references", "rename", "replace", "restrict",
        "return", "returns", "revoke", "right", "rollback", "row", "rows", "savepoint", "schema", "select", "set", "some", "table",
        "temp", "temporary", "then", "to", "transaction", "trigger", "truncate", "unbounded", "union", "unique", "update", "using",
        "values", "view", "when", "where", "while", "window", "with", "within", "without",
    ];

    private static readonly string[] PostgresKeywords =
    [
        "always", "analyze", "array", "authorization", "concurrently", "conflict", "continue", "copy", "declare", "deferrable",
        "definer", "do", "domain", "elsif", "exception", "execute", "exit", "extension", "false", "foreach", "generated", "identity",
        "ilike", "immutable", "inherits", "invoker", "language", "lateral", "limit", "listen", "loop", "materialized", "notify",
        "nothing", "offset", "owned", "perform", "plpgsql", "policy", "raise", "notice", "refresh", "returning", "security", "sequence",
        "setof", "show", "similar", "stable", "strict", "tablespace", "true", "type", "vacuum", "verbose", "volatile", "stored",
        // PL/pgSQL, for function and DO bodies
        "alias", "assert", "call", "constant", "diagnostics", "get", "inout", "out", "query", "sqlstate", "variadic",
    ];

    private static readonly string[] SqlServerKeywords =
    [
        "apply", "break", "catch", "checkpoint", "clustered", "continue", "dbcc", "deallocate", "declare", "deny", "exec", "execute",
        "go", "goto", "holdlock", "identity", "identity_insert", "include", "kill", "matched", "merge", "nocount", "nolock",
        "nonclustered", "offset", "option", "output", "pivot", "print", "proc", "raiserror", "readuncommitted", "recompile", "revert",
        "throw", "top", "tran", "try", "unpivot", "use", "waitfor", "xact_abort",
    ];

    private static readonly string[] SqliteKeywords =
    [
        "abort", "analyze", "attach", "autoincrement", "conflict", "detach", "do", "fail", "false", "glob", "ignore", "indexed",
        "isnull", "limit", "match", "nocase", "nothing", "notnull", "offset", "pragma", "regexp", "reindex", "returning", "strict",
        "true", "vacuum", "virtual",
    ];

    private static readonly string[] MySqlKeywords =
    [
        "auto_increment", "call", "charset", "continue", "declare", "definer", "delimiter", "deterministic", "describe", "duplicate",
        "elseif", "engine", "execute", "false", "handler", "ignore", "iterate", "leave", "limit", "lock", "loop", "offset", "regexp",
        "repeat", "rlike", "show", "signal", "straight_join", "tables", "true", "unlock", "unsigned", "until", "use", "zerofill",
    ];

    private static readonly string[] CommonTypes =
    [
        "bigint", "char", "character", "date", "decimal", "double", "float", "int", "integer", "numeric", "precision", "real",
        "smallint", "text", "time", "timestamp", "varchar", "varying",
    ];

    private static readonly string[] PostgresTypes =
    [
        "bigserial", "bit", "bool", "boolean", "bytea", "cidr", "citext", "float4", "float8", "inet", "int2", "int4", "int8",
        "interval", "json", "jsonb", "macaddr", "money", "oid", "record", "regclass", "serial", "smallserial", "timestamptz",
        "timetz", "tsquery", "tsvector", "uuid", "varbit", "void", "xml", "zone",
    ];

    private static readonly string[] SqlServerTypes =
    [
        "binary", "bit", "datetime", "datetime2", "datetimeoffset", "geography", "geometry", "hierarchyid", "image", "money",
        "nchar", "ntext", "nvarchar", "rowversion", "smalldatetime", "smallmoney", "sql_variant", "sysname", "tinyint",
        "uniqueidentifier", "varbinary", "xml",
    ];

    private static readonly string[] SqliteTypes = ["blob", "boolean", "datetime"];

    private static readonly string[] MySqlTypes =
    [
        "binary", "bit", "blob", "bool", "boolean", "datetime", "enum", "json", "longblob", "longtext", "mediumblob", "mediumint",
        "mediumtext", "tinyblob", "tinyint", "tinytext", "varbinary",
    ];

    private static readonly string[] CommonFunctions =
    [
        "cume_dist", "first_value", "last_value", "lower", "ntile", "percent_rank", "power", "sqrt", "upper", "mod", "exp", "ln", "sign",
    ];

    private static readonly string[] PostgresFunctions =
    [
        "array_length", "array_to_string", "btrim", "char_length", "clock_timestamp", "current_setting", "currval", "date_part",
        "json_agg", "json_build_object", "jsonb_set", "jsonb_array_elements", "lpad", "ltrim", "nextval", "pg_sleep", "regexp_matches",
        "repeat", "reverse", "rpad", "rtrim", "setval", "strpos", "to_json", "to_jsonb", "to_number", "translate", "trunc", "version",
        "make_date", "make_interval", "coalesce", "json_object_agg", "row_to_json", "string_to_array", "array_append", "cardinality",
    ];

    private static readonly string[] SqlServerFunctions =
    [
        "app_name", "checksum", "choose", "concat_ws", "count_big", "db_name", "error_line", "error_message", "error_number",
        "error_procedure", "error_severity", "error_state", "hashbytes", "host_name", "isjson", "json_query", "ltrim", "object_name",
        "patindex", "quotename", "replicate", "reverse", "rtrim", "schema_name", "suser_sname", "sysutcdatetime", "translate",
        "user_name", "datefromparts", "string_escape", "power", "space", "str", "unicode", "parse", "try_parse", "row_number",
    ];

    private static readonly string[] SqliteFunctions =
    [
        "char", "coalesce", "json", "json_array", "json_group_array", "json_group_object", "json_object", "likelihood", "ltrim",
        "rtrim", "soundex", "unicode", "unixepoch", "zeroblob", "sqlite_version", "format", "concat_ws", "octet_length",
    ];

    private static readonly string[] MySqlFunctions =
    [
        "char", "curtime", "date", "day", "hour", "ltrim", "md5", "minute", "month", "repeat", "reverse", "rtrim", "sha2", "sysdate",
        "time_format", "utc_timestamp", "version", "week", "year", "json_arrayagg", "json_objectagg", "json_unquote", "lpad", "rpad",
    ];

    private static readonly Dictionary<DbKind, Vocabulary> Cache = new();

    /// <summary>The words of an engine: keywords and types in one map (a type wins), functions apart.</summary>
    internal sealed record Vocabulary(Dictionary<string, SqlSyntax> Words, HashSet<string> Functions)
    {
        public Dictionary<string, SqlSyntax>.AlternateLookup<ReadOnlySpan<char>> WordLookup { get; } =
            Words.GetAlternateLookup<ReadOnlySpan<char>>();

        public HashSet<string>.AlternateLookup<ReadOnlySpan<char>> FunctionLookup { get; } =
            Functions.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    public static Vocabulary For(DbKind kind)
    {
        lock (Cache)
        {
            if (!Cache.TryGetValue(kind, out var v)) Cache[kind] = v = Build(kind);
            return v;
        }
    }

    private static Vocabulary Build(DbKind kind)
    {
        var words = new Dictionary<string, SqlSyntax>(StringComparer.OrdinalIgnoreCase);
        // The completion lists hold phrases ("GROUP BY", "WITH (NOLOCK)"): only their plain words count.
        foreach (var phrase in SqlCompletionVocabulary.Keywords(kind).Concat(SqlCompletionVocabulary.StatementKeywords(kind)))
            foreach (var word in phrase.Split(' '))
                if (word.Length > 0 && word.All(c => char.IsAsciiLetter(c) || c == '_')) words[word] = SqlSyntax.Keyword;
        var (keywords, types) = kind switch
        {
            DbKind.Postgres => (PostgresKeywords, PostgresTypes),
            DbKind.SqlServer => (SqlServerKeywords, SqlServerTypes),
            DbKind.MySql => (MySqlKeywords, MySqlTypes),
            DbKind.Sqlite => (SqliteKeywords, SqliteTypes),
            _ => throw DbKinds.NotRelational(kind),
        };
        foreach (var w in CommonKeywords.Concat(keywords)) words[w] = SqlSyntax.Keyword;
        foreach (var w in CommonTypes.Concat(types)) words[w] = SqlSyntax.Type;
        // A type the completion offers among the keywords ("NVARCHAR") is still a type.
        if (kind == DbKind.SqlServer) words["nvarchar"] = SqlSyntax.Type;

        var functions = new HashSet<string>(SqlCompletionVocabulary.Functions(kind), StringComparer.OrdinalIgnoreCase);
        functions.UnionWith(CommonFunctions);
        functions.UnionWith(kind switch
        {
            DbKind.Postgres => PostgresFunctions,
            DbKind.SqlServer => SqlServerFunctions,
            DbKind.MySql => MySqlFunctions,
            DbKind.Sqlite => SqliteFunctions,
            _ => throw DbKinds.NotRelational(kind),
        });
        return new Vocabulary(words, functions);
    }
}
