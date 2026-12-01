namespace DbExplorer.Core.Updates;

/// <summary>The notes of one published version.</summary>
/// <param name="Version">SemVer text as in the tag, with or without a leading "v".</param>
/// <param name="Date">ISO date of the release as the generator wrote it, or null.</param>
public sealed record ChangelogRelease(string Version, string? Date, IReadOnlyList<ChangelogEntry> Entries);
