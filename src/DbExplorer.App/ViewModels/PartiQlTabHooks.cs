using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>What a PartiQL tab needs from the shell.</summary>
/// <param name="ResolveSessionAsync">The live session of the connection, opening it when needed (a Run only). Throws a
/// <see cref="ConnectionStageException"/> naming the failing step, or an <see cref="InvalidOperationException"/>.</param>
/// <param name="FindSession">The session when it is already open, else null. Completion and the live scan warning use this
/// one: they never connect.</param>
/// <param name="Dialogs">Asks before a costly full Scan.</param>
/// <param name="Status">The status bar: a read shows there with its Cancel button. Without it reads still run.</param>
/// <param name="Store">Keeps the unsaved text between runs; null disables the autosave.</param>
/// <param name="WriteGate">Read-only and production check every write asks first; null in tests that never write, and then no write runs.</param>
/// <param name="ItemEditing">Whether the engine allows writes at all; null reads <c>EngineCapabilities.HasItemEditing</c>. A seam for tests while the capability is dark.</param>
public sealed record PartiQlTabHooks(
    Func<ConnectionConfig, CancellationToken, Task<DocumentSession>> ResolveSessionAsync,
    Func<Guid, DocumentSession?> FindSession,
    IDialogService Dialogs,
    StatusModel? Status = null,
    ScriptSessionStore? Store = null,
    DocumentWriteGate? WriteGate = null,
    Func<DbKind, bool>? ItemEditing = null);
