namespace DbExplorer.Core.Scripting.PartiQl;

/// <summary>
/// What a PartiQL statement is, decided on its first significant token. Everything that is not provably
/// <see cref="Select"/> is treated as a write by the production gate, so a mistake here can only make the gate stricter.
/// </summary>
public enum PartiQlStatementKind { Select, Insert, Update, Delete, Unsupported }
