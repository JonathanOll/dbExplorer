using DbExplorer.Core.Documents;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.App.ViewModels;

public sealed partial class PartiQlTabViewModel
{
    /// <summary>
    /// Completion at <paramref name="caret"/>. It reads only what the open session already holds (table names, cached
    /// describes): it never connects, describes or reads an item.
    /// </summary>
    public IReadOnlyList<CompletionItem> Complete(int caret, int max = 200)
    {
        var session = _hooks.FindSession(Connection.Id);
        return PartiQlCompletion.Complete(Text, caret, session is { IsClosed: false } ? new SessionSchema(session) : null, max);
    }

    private sealed class SessionSchema(Core.Sessions.DocumentSession session) : IPartiQlSchema
    {
        public IReadOnlyList<string> Tables => session.Tables;

        public IReadOnlyList<string>? IndexesOf(string table) =>
            session.TryGetDescription(table, out var d) ? d.Indexes.Select(i => i.Name).ToList() : null;

        public IReadOnlyList<string>? KeyAttributesOf(string table, string? index)
        {
            if (!session.TryGetDescription(table, out var d)) return null;
            var keys = index is null
                ? d.Keys
                : d.Indexes.FirstOrDefault(i => string.Equals(i.Name, index, StringComparison.Ordinal))?.Keys;
            return keys?.Select(k => k.Name).ToList();
        }
    }
}
