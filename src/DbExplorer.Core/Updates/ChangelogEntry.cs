namespace DbExplorer.Core.Updates;

/// <summary>One line of a release's notes.</summary>
/// <param name="Kind">"feat", "fix" or "perf": the group the entry is shown under.</param>
/// <param name="Scope">The Conventional Commits scope ("editor"), or null.</param>
/// <param name="Text">The user-facing sentence (the commit's Release-note trailer or its subject).</param>
public sealed record ChangelogEntry(string Kind, string? Scope, string Text);
