using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>Where go to definition (F12, Ctrl+click) opens what the script names: wired to the main window's tabs. Ctrl+click opens a view's data, F12 its source.</summary>
/// <param name="OpenTable">Opens the data of a table in a tab.</param>
/// <param name="OpenColumn">Opens the table and scrolls to the column.</param>
/// <param name="OpenViewDefinition">Reads a view's source and shows it in a script tab.</param>
/// <param name="OpenRoutineDefinition">Reads a procedure's or function's source and shows it in a script tab.</param>
public sealed record ScriptNavigation(
    Func<Session, TableRef, Task> OpenTable,
    Func<Session, TableRef, string, Task> OpenColumn,
    Func<Session, TableRef, Task> OpenViewDefinition,
    Func<Session, RoutineInfo, Task> OpenRoutineDefinition);

// Hover card and go to definition: what the name at a point of the script is, and where it leads.
public sealed partial class ScriptTabViewModel
{
    private Session? KnownSession => _session ?? _hooks.FindSession?.Invoke(Connection.Id);

    /// <summary>
    /// What the name at <paramref name="offset"/> of the script stands for, from the loaded schema only (the cached names when the
    /// connection is not open: <see cref="SqlSymbol.Table"/> is then a placeholder without types); null for none.
    /// </summary>
    public SqlSymbol? SymbolAt(int offset) =>
        SqlNameResolver.ResolveAt(Text, offset, CompletionSchema, Connection.Kind, KnownSession?.Routines);

    /// <summary>Why go to definition cannot run at <paramref name="offset"/> (the menu item's tooltip); null when it can.</summary>
    public string? GoToDefinitionDisabledReason(int offset) => DisabledReason(SymbolAt(offset));

    private string? DisabledReason(SqlSymbol? symbol) => symbol switch
    {
        null => KnownSession is null && CompletionSchema is null
            ? "Connect to go to definitions: the names are read from the loaded schema."
            : "Put the caret on a table, view, column, alias, CTE or routine.",
        { Kind: SqlSymbolKind.Function } f => $"{f.Name.ToUpperInvariant()} is a built-in function: it has no definition to open.",
        _ => null,
    };

    /// <summary>
    /// Goes to what the name at <paramref name="offset"/> stands for: an alias or a CTE to its declaration in the script, a table
    /// to its data, a column to its table, a view or a routine to its source. What cannot be gone to is said in the status bar.
    /// </summary>
    /// <param name="offset">A character offset inside the name.</param>
    /// <param name="preferData">Ctrl+click: a view opens its data like a table, not its source (F12 and the menu keep the source).</param>
    public async Task GoToDefinitionAsync(int offset, bool preferData = false)
    {
        var symbol = SymbolAt(offset);
        var reason = DisabledReason(symbol);
        if (reason is not null || symbol is null)
        {
            _status.Info(reason ?? "Nothing to go to here.");
            return;
        }

        // A name of the script itself: its declaration, unless the point is on it already (then what it stands for).
        // A column of a CTE or derived table is declared in that select list.
        if (symbol is { Kind: SqlSymbolKind.Alias or SqlSymbolKind.Cte or SqlSymbolKind.Column, Declaration: { } at } && at != symbol.Start)
        {
            var length = SymbolAt(at)?.Length ?? symbol.Length;
            RevealRequested?.Invoke(at, at + length);
            return;
        }
        if (symbol.Table is { } virtualTable && symbol.IsVirtual)
        {
            _status.Info($"{virtualTable.Ref.Name} is declared in this statement.");
            return;
        }
        if (_hooks.Navigation is not { } navigation)
        {
            _status.Info("Go to definition cannot open objects here.");
            return;
        }
        // The names came from the cache when the tab was not connected: the table is then looked up again in the live schema.
        var fromCache = KnownSession is null;
        Session? session;
        try { session = KnownSession ?? await _hooks.ResolveSession(CancellationToken.None); }
        catch (Exception e)
        {
            _status.Error(e.Message);
            return;
        }
        if (session is null) return;
        if (fromCache && GoneSince(session, symbol) is { } gone)
        {
            _status.Error(gone);
            return;
        }

        switch (symbol)
        {
            case { Kind: SqlSymbolKind.Routine, Routine: { } routine }:
                await navigation.OpenRoutineDefinition(session, routine);
                break;
            case { Kind: SqlSymbolKind.Column, Table: { } owner, Column: { } column }:
                await navigation.OpenColumn(session, owner.Ref, column.Name);
                break;
            case { Table: { IsView: true } view }:
                if (preferData) await navigation.OpenTable(session, view.Ref);
                else await navigation.OpenViewDefinition(session, view.Ref);
                break;
            case { Table: { } table }:
                await navigation.OpenTable(session, table.Ref);
                break;
            default:
                _status.Info("Nothing to go to here.");
                break;
        }
    }

    /// <summary>
    /// The message for a table or column of the cached names that the freshly connected database no longer has (the cache can be
    /// older than the database); null when it is still there. Navigation only passes names on, so a placeholder never reaches the table editor.
    /// </summary>
    private string? GoneSince(Session session, SqlSymbol symbol)
    {
        if (symbol.Table is not { } table || symbol.IsVirtual || symbol.Kind is SqlSymbolKind.Routine) return null;
        var live = session.Schema.FirstOrDefault(t => t.Ref == table.Ref);
        if (live is null) return $"Table {table.Ref} no longer exists in {Connection.Name} (the schema changed since it was cached).";
        if (symbol.Column is { } column && !live.Columns.Any(c => string.Equals(c.Name, column.Name, StringComparison.OrdinalIgnoreCase)))
            return $"Column {table.Ref}.{column.Name} no longer exists in {Connection.Name} (the schema changed since it was cached).";
        return null;
    }
}
