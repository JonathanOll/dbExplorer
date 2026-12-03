namespace DbExplorer.Core.Documents;

/// <summary>
/// One attribute value of a document item, SDK-free. Numbers keep the exact text the server sent: a DynamoDB number
/// has up to 38 digits and exponents up to 125, which no <c>decimal</c> or <c>double</c> round-trips.
/// </summary>
public abstract record DocumentValue;

public sealed record DocString(string Text) : DocumentValue;

/// <summary>A number as the text the server sent (<c>12345678901234567890123456789012345678</c>, <c>1E+125</c>).</summary>
public sealed record DocNumber(string Text) : DocumentValue;

public sealed record DocBinary(byte[] Bytes) : DocumentValue;

public sealed record DocBool(bool Value) : DocumentValue;

public sealed record DocNull : DocumentValue;

public sealed record DocList(IReadOnlyList<DocumentValue> Items) : DocumentValue;

/// <summary>A map; entries keep the order they were given, which is the order the grid and the JSON show.</summary>
public sealed record DocMap(IReadOnlyList<KeyValuePair<string, DocumentValue>> Entries) : DocumentValue;

public sealed record DocStringSet(IReadOnlyList<string> Items) : DocumentValue;

/// <summary>A set of numbers, each kept as the text the server sent.</summary>
public sealed record DocNumberSet(IReadOnlyList<string> Items) : DocumentValue;

public sealed record DocBinarySet(IReadOnlyList<byte[]> Items) : DocumentValue;
