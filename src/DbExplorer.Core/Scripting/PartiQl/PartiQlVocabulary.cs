using System.Collections.Frozen;

namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>
/// The PartiQL words DynamoDB knows, for colouring and completion. Source: the AWS "PartiQL for DynamoDB" reference
/// (https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/ql-reference.html): statements, then the function list.
/// Matching is ASCII case-insensitive.
/// </summary>
public static class PartiQlVocabulary
{
    /// <summary>Includes the write words phase 4 will run: they colour even though a phase 3 run refuses them.</summary>
    public static IReadOnlyList<string> Keywords { get; } =
    [
        "SELECT", "FROM", "WHERE", "AND", "OR", "NOT", "IN", "BETWEEN", "IS", "NULL", "MISSING", "ORDER", "BY", "ASC", "DESC",
        "AS", "EXISTS", "INSERT", "INTO", "VALUE", "UPDATE", "SET", "REMOVE", "DELETE", "REPLACE", "UPSERT",
    ];

    public static IReadOnlyList<string> Functions { get; } =
        ["begins_with", "contains", "attribute_type", "size", "exists", "missing"];

    internal static readonly FrozenSet<string> KeywordSet = Keywords.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    internal static readonly FrozenSet<string> FunctionSet = Functions.ToFrozenSet(StringComparer.OrdinalIgnoreCase);
}
