using DbExplorer.Core.Config;
using DbExplorer.Core.Model;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Claude;

/// <summary>What the MCP server asks of the running app.</summary>
public sealed record ClaudeAppRequest(string Op, Guid? ConnectionId = null, string? Title = null, string? Sql = null,
    IReadOnlyList<ClaudeAction>? Actions = null, Guid? TabId = null)
{
    public const string OpenActions = "open_actions";
    public const string OpenScript = "open_script";
    public const string ActiveTab = "get_active_tab";
    public const string UpdateActions = "update_actions";

    /// <summary>The tab's introduction; null in an update keeps it, empty removes it.</summary>
    public string? Description { get; init; }

    /// <summary>The tab's icon name, like <see cref="Description"/>.</summary>
    public string? Icon { get; init; }
}

/// <summary>One button Claude proposes: the SQL it runs and on which connection.</summary>
/// <param name="Id">In an update, the action of the tab this one is; null for a new one. What an existing action leaves null
/// (description, SQL, section, icon, note) stays as it is; an empty text removes it.</param>
public sealed record ClaudeAction(Guid ConnectionId, string Label, string? Description, string? Sql, Guid? Id = null)
{
    public string? Section { get; init; }

    public string? Icon { get; init; }

    public string? Note { get; init; }

    /// <summary>Rules on the result; null in an update keeps those of the action.</summary>
    public ActionChecks? Checks { get; init; }
}

/// <summary>The action tab in front of the user, without any result.</summary>
public sealed record ClaudeActionTab(Guid TabId, string Title, IReadOnlyList<ClaudeActionInfo> Actions)
{
    public string? Description { get; init; }

    public string? Icon { get; init; }

    /// <summary>The tab as Claude gets it: stored secrets masked, then long SQL cut.</summary>
    public ClaudeActionTab AsServed(AppConfig config, ISecretProtector protector) =>
        // Scrubbed before it is cut, so no part of a secret survives at an edge.
        (this with { Actions = Actions.Select(a => a with { Sql = SecretScrubber.Scrub(a.Sql, config, protector) }).ToList() })
        .Cut(ClaudeText.MaxOutput);

    /// <summary>
    /// The same tab with at most <paramref name="budget"/> characters of SQL, shared fairly: what a short action leaves goes
    /// to the longer ones. A cut one says so.
    /// </summary>
    public ClaudeActionTab Cut(int budget)
    {
        var kept = new int[Actions.Count];
        var left = budget;
        var rank = 0;
        foreach (var (sql, i) in Actions.Select((a, i) => (a.Sql, i)).OrderBy(x => x.Sql.Length))
        {
            var take = Math.Min(sql.Length, left / (Actions.Count - rank++));
            if (take > 0 && take < sql.Length && char.IsHighSurrogate(sql[take - 1])) take--;
            kept[i] = take;
            left -= take;
        }
        return this with
        {
            Actions = Actions.Select((a, i) => kept[i] < a.Sql.Length ? a with { Sql = a.Sql[..kept[i]], SqlCut = true } : a).ToList(),
        };
    }
}

public sealed record ClaudeActionInfo(Guid Id, Guid ConnectionId, string ConnectionName, string Label, string? Description,
    string Sql, bool SqlCut = false,
    ActionChecks? Checks = null)
{
    public string? Section { get; init; }

    public string? Icon { get; init; }

    public string? Note { get; init; }
}

/// <summary>The script tab in front of the user.</summary>
/// <param name="LastError">The error of the tab's last run; null when there is none or it may not be shared.</param>
/// <param name="Note">Why something is left out.</param>
public sealed record ClaudeActiveTab(Guid ConnectionId, string ConnectionName, string Title, string Sql, string? LastError, string? Note);

/// <summary>The app's answer; <see cref="Message"/> says why when <see cref="Ok"/> is false.</summary>
public sealed record ClaudeAppReply(bool Ok, string? Message = null, ClaudeActiveTab? Tab = null)
{
    /// <summary>Set instead of <see cref="Tab"/> when the tab in front is an action tab.</summary>
    public ClaudeActionTab? ActionTab { get; init; }

    /// <summary>The action tab that was opened or updated, and its actions in order.</summary>
    public Guid? TabId { get; init; }

    public IReadOnlyList<Guid>? ActionIds { get; init; }
}

/// <summary>The running app as the MCP server sees it.</summary>
public interface IClaudeApp
{
    Task<ClaudeAppReply> SendAsync(ClaudeAppRequest request, CancellationToken ct);
}

/// <summary>
/// The local channel between the two processes: a named pipe of the current Windows user (never reachable from the
/// network), one JSON line each way per connection. There is one pipe per data folder.
/// </summary>
[SupportedOSPlatform("windows")]
public static class ClaudeBridge
{
    public const int MaxMessageBytes = 1_000_000;
    private static readonly TimeSpan IoTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    public const string NotRunning =
        "dbExplorer is not answering: start it (with the Claude Code integration turned on) and try again.";

    public const string StartFailed = "dbExplorer is not running and could not be started.";

    public const string StartTimedOut =
        "dbExplorer was started but is not answering yet: check that the Claude Code integration is turned on, then try again.";

    /// <summary>How long a client waits for an app it started to listen (start-up, restoring tabs, first paint).</summary>
    public static readonly TimeSpan DefaultStartTimeout = TimeSpan.FromSeconds(40);

    public static string PipeName(string dataDirectory)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var key = identity.User!.Value + "|" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory)).ToUpperInvariant();
        return "dbExplorer.claude." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..24];
    }

    /// <summary>
    /// Creates the server end: only this user may open it, remote logons are denied, and it fails when the name is taken
    /// (another instance of the app, or a squatter).
    /// </summary>
    internal static NamedPipeServerStream CreateServer(string pipeName)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.SetOwner(identity.User!);   // the client checks it; an elevated process would default to Administrators
        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    /// <summary>
    /// Serves requests one at a time until disposed. Returns null when the pipe cannot be created (another instance of the
    /// app already listens).
    /// </summary>
    public static IDisposable? Listen(string pipeName, Func<ClaudeAppRequest, CancellationToken, Task<ClaudeAppReply>> handle)
    {
        NamedPipeServerStream server;
        try { server = CreateServer(pipeName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        var listener = new Listener(server);
        _ = Task.Run(() => listener.RunAsync(handle));
        return listener;
    }

    private sealed class Listener(NamedPipeServerStream server) : IDisposable
    {
        private readonly CancellationTokenSource _stop = new();

        public async Task RunAsync(Func<ClaudeAppRequest, CancellationToken, Task<ClaudeAppReply>> handle)
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                {
                    await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                    try { await ServeAsync(handle).ConfigureAwait(false); }
                    catch (Exception e) when (e is IOException or OperationCanceledException or JsonException or InvalidDataException)
                    {
                        // A client that hangs, leaves or sends garbage only loses its own request.
                    }
                    if (server.IsConnected || !_stop.IsCancellationRequested) server.Disconnect();
                }
            }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            catch (Exception) { /* the pipe broke for good: the app goes on without it */ }
            finally { await server.DisposeAsync().ConfigureAwait(false); }
        }

        private async Task ServeAsync(Func<ClaudeAppRequest, CancellationToken, Task<ClaudeAppReply>> handle)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            timeout.CancelAfter(IoTimeout);
            var request = JsonSerializer.Deserialize<ClaudeAppRequest>(await ReadLineAsync(server, timeout.Token).ConfigureAwait(false));
            ClaudeAppReply reply;
            if (request?.Op is null) reply = new ClaudeAppReply(false, "Unreadable request.");
            else
            {
                try { reply = await handle(request, timeout.Token).ConfigureAwait(false); }
                catch (Exception e) when (e is not OperationCanceledException) { reply = new ClaudeAppReply(false, "dbExplorer could not do it."); }
            }
            await WriteLineAsync(server, JsonSerializer.Serialize(reply), timeout.Token).ConfigureAwait(false);
            // The reply must be read before the pipe is disconnected.
            await server.ReadAsync(new byte[1], timeout.Token).ConfigureAwait(false);
        }

        public void Dispose()
        {
            _stop.Cancel();
            server.Dispose();   // at once: a new listener may need the name right away
        }
    }

    /// <summary>
    /// The client end, used by the MCP server. With <paramref name="startApp"/> a request to open a tab starts the app when
    /// it is closed and waits for it (the other requests read what the user sees: with no app there is nothing to read).
    /// </summary>
    public sealed class Client(string pipeName, Action? startApp = null, TimeSpan? startTimeout = null) : IClaudeApp
    {
        private readonly SemaphoreSlim _starting = new(1, 1);
        private readonly TimeSpan _startTimeout = startTimeout ?? DefaultStartTimeout;

        public async Task<ClaudeAppReply> SendAsync(ClaudeAppRequest request, CancellationToken ct)
        {
            var first = await TryAsync(request, ct).ConfigureAwait(false);
            if (first.Reached || startApp is null || request.Op is not (ClaudeAppRequest.OpenScript or ClaudeAppRequest.OpenActions))
                return first.Reply;
            return await StartThenSendAsync(request, ct).ConfigureAwait(false);
        }

        // One app is started, however many requests wait: in this process by the semaphore, across the MCP servers of several
        // Claude Code sessions by the named one (the app that came up is found by the retry made once the gate is ours).
        private async Task<ClaudeAppReply> StartThenSendAsync(ClaudeAppRequest request, CancellationToken ct)
        {
            await _starting.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                using var gate = new Semaphore(1, 1, "Local\\" + pipeName + ".start");
                var owned = await Task.Run(() => gate.WaitOne(_startTimeout + TimeSpan.FromSeconds(5)), ct).ConfigureAwait(false);
                try
                {
                    var attempt = await TryAsync(request, ct).ConfigureAwait(false);
                    if (attempt.Reached) return attempt.Reply;

                    try { startApp!(); }
                    catch (Exception e) when (e is not OperationCanceledException) { return new ClaudeAppReply(false, StartFailed); }

                    var clock = Stopwatch.StartNew();
                    while (true)
                    {
                        attempt = await TryAsync(request, ct).ConfigureAwait(false);
                        if (attempt.Reached) return attempt.Reply;
                        if (clock.Elapsed > _startTimeout) return new ClaudeAppReply(false, StartTimedOut);
                        await Task.Delay(200, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    if (owned) gate.Release();
                }
            }
            finally
            {
                _starting.Release();
            }
        }

        /// <param name="Reached">An app listens (or is busy answering): starting another one would only open a second window.</param>
        private readonly record struct Attempt(bool Reached, ClaudeAppReply Reply);

        private async Task<Attempt> TryAsync(ClaudeAppRequest request, CancellationToken ct)
        {
            var reached = false;
            try
            {
                // CurrentUserOnly: refuses a pipe another account created under the same name.
                await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    TokenImpersonationLevel.Identification);
                await pipe.ConnectAsync(ConnectTimeout, ct).ConfigureAwait(false);
                reached = true;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(IoTimeout);
                await WriteLineAsync(pipe, JsonSerializer.Serialize(request), timeout.Token).ConfigureAwait(false);
                var line = await ReadLineAsync(pipe, timeout.Token).ConfigureAwait(false);
                return new Attempt(true, JsonSerializer.Deserialize<ClaudeAppReply>(line) ?? new ClaudeAppReply(false, NotRunning));
            }
            catch (Exception e) when (!ct.IsCancellationRequested
                && e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException or JsonException or InvalidDataException)
            {
                // A pipe that exists but did not take us in time is an app busy with another request, not a closed one.
                return new Attempt(reached || e is TimeoutException && PipeExists(), new ClaudeAppReply(false, NotRunning));
            }
        }

        private bool PipeExists()
        {
            try { return File.Exists(@"\\.\pipe\" + pipeName); }
            catch (Exception) { return false; }
        }
    }

    private static async Task WriteLineAsync(Stream stream, string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json + "\n");
        if (bytes.Length > MaxMessageBytes) throw new InvalidDataException("The message is too long.");
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<string> ReadLineAsync(Stream stream, CancellationToken ct)
    {
        using var message = new MemoryStream();
        var buffer = new byte[4096];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) throw new IOException("The pipe closed before the message ended.");
            var end = Array.IndexOf(buffer, (byte)'\n', 0, read);
            message.Write(buffer, 0, end < 0 ? read : end);
            if (message.Length > MaxMessageBytes) throw new InvalidDataException("The message is too long.");
            if (end >= 0) return Encoding.UTF8.GetString(message.ToArray());
        }
    }
}
