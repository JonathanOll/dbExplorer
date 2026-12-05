using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

// Document tables (DynamoDB): one tab per connection and table, reading through the tree's connection.
public sealed partial class MainViewModel
{
    /// <summary>
    /// Shows the tab of <paramref name="table"/> on <paramref name="config"/>: the open one when there is one, else a new tab,
    /// selected. A new tab reads its first page at once unless <paramref name="restored"/> (it then waits for F5 or Read).
    /// </summary>
    public DocumentTabViewModel OpenDocumentTable(ConnectionConfig config, string table, DocumentQuerySpec? spec = null, bool restored = false)
    {
        if (Tabs.OfType<DocumentTabViewModel>().FirstOrDefault(t => t.Connection.Id == config.Id
                && string.Equals(t.Table, table, StringComparison.Ordinal)) is { } open)
        {
            ActiveTab = open;
            return open;
        }

        var latest = Tree.Config.Connections.FirstOrDefault(c => c.Id == config.Id) ?? config;
        var tab = new DocumentTabViewModel(latest, table, DocumentHooks(), spec, restored);
        Tabs.Add(tab);
        ActiveTab = tab;
        if (!restored) _ = tab.EnsureLoadedAsync();
        return tab;
    }

    private DocumentTabHooks DocumentHooks() => new(ResolveDocumentSessionAsync, Tree.Dialogs, Status, new DocumentWriteGate(Guard), Tree.FindDocumentSession, null, _scriptDialogs);

    private PartiQlTabHooks PartiQlHooks() => new(ResolveDocumentSessionAsync, Tree.FindDocumentSession, Tree.Dialogs, Status, _scriptStore, new DocumentWriteGate(Guard));

    /// <summary>
    /// The live document session of a connection, connecting it through the tree first (its node follows). Throws with the
    /// connect failure, so the tab shows why.
    /// </summary>
    private async Task<DocumentSession> ResolveDocumentSessionAsync(ConnectionConfig tabConfig, CancellationToken ct)
    {
        var config = Tree.Config.Connections.FirstOrDefault(c => c.Id == tabConfig.Id)
            ?? throw new InvalidOperationException($"The connection '{tabConfig.Name}' no longer exists.");
        // Another tab may be connecting it already: wait for its outcome instead of being told "still connecting".
        while (Tree.NodeOf(config.Id) is { State: ConnectionState.Connecting }) await Task.Delay(40, ct);
        var session = await Tree.EnsureDocumentConnectedAsync(config, ct);
        ct.ThrowIfCancellationRequested();
        if (session is not null) return session;
        var reason = Tree.NodeOf(config.Id)?.ErrorMessage;
        throw new InvalidOperationException(reason is null ? $"{config.Name} is not available (see the status bar)." : $"{config.Name} is not available: {reason}");
    }
}
