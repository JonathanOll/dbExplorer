using System.Reflection;
using DbExplorer.Core.Updates;

namespace DbExplorer.App.Updates;

/// <summary>Reads the changelog CI embedded in the app. A build without it (a dev build) simply has no notes.</summary>
internal static class ChangelogSource
{
    /// <summary>The manifest name set by the csproj (<c>LogicalName</c>).</summary>
    internal const string ResourceName = "changelog.json";

    /// <summary>The embedded notes, newest first; empty when there is no resource or it cannot be read. Never throws.</summary>
    public static IReadOnlyList<ChangelogRelease> Load() => Load(typeof(ChangelogSource).Assembly);

    internal static IReadOnlyList<ChangelogRelease> Load(Assembly assembly)
    {
        try
        {
            using var stream = assembly.GetManifestResourceStream(ResourceName);
            return Read(stream);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.TraceWarning($"Reading the changelog failed: {ex.Message}");
            return [];
        }
    }

    internal static IReadOnlyList<ChangelogRelease> Read(Stream? stream)
    {
        if (stream is null) return [];
        using var reader = new StreamReader(stream);
        return Changelog.Parse(reader.ReadToEnd());
    }
}
