using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>What a document tab needs from the shell.</summary>
/// <param name="ResolveSessionAsync">The live session of the connection, opening it when needed. Throws (a
/// <see cref="ConnectionStageException"/> naming the failing step, or an <see cref="InvalidOperationException"/>) when the
/// connection cannot be opened or no longer exists.</param>
/// <param name="Dialogs">Asks before a costly full Scan.</param>
/// <param name="Status">The status bar: a read shows there with its Cancel button, as in a table tab. Without it reads still
/// run, cancellable only through the tab.</param>
/// <param name="WriteGate">Read-only and production check every write asks first; null in tests that never write.</param>
public sealed record DocumentTabHooks(
    Func<ConnectionConfig, CancellationToken, Task<DocumentSession>> ResolveSessionAsync,
    IDialogService Dialogs,
    StatusModel? Status = null,
    DocumentWriteGate? WriteGate = null);
