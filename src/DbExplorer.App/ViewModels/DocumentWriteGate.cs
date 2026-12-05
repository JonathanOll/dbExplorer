using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

public enum WriteKind { Update, Create, Delete, PartiQl }

public enum WriteDecision { Allowed, RefusedReadOnly, Declined }

/// <summary>
/// The App side of the document write seam: read-only is refused with the status text and no dialog, production asks once
/// through <see cref="ProductionGuard"/>. The caller passes the session's live config; Core refuses read-only again.
/// </summary>
public sealed class DocumentWriteGate(ProductionGuard guard)
{
    /// <summary>The status text of a refused write.</summary>
    public static string ReadOnlyText => ReadOnlyViolation.Text;

    /// <summary>Whether a write asks the production dialog (a delete then skips its own plain confirmation).</summary>
    public bool IsProduction(ConnectionConfig liveConfig) => guard.IsProduction(liveConfig);

    /// <param name="approval">The tab's "do not ask again"; ignored for a delete, which always asks.</param>
    public async Task<WriteDecision> AskAsync(
        ConnectionConfig liveConfig, WriteKind kind, string table, IReadOnlyList<string> items, ProductionApproval? approval)
    {
        if (liveConfig.ReadOnly) return WriteDecision.RefusedReadOnly;
        if (!guard.IsProduction(liveConfig)) return WriteDecision.Allowed;

        var allowed = await guard.AllowAsync([liveConfig], Action(kind, table, items.Count), items,
            kind == WriteKind.Delete ? null : approval);
        return allowed ? WriteDecision.Allowed : WriteDecision.Declined;
    }

    private static string Action(WriteKind kind, string table, int count) => kind switch
    {
        WriteKind.Update => $"Update 1 item in \"{table}\"",
        WriteKind.Create => $"Create 1 item in \"{table}\"",
        WriteKind.Delete => $"Delete 1 item from \"{table}\"",
        _ => count == 1 ? "Run 1 PartiQL statement that writes" : $"Run {count} PartiQL statements that write",
    };
}
