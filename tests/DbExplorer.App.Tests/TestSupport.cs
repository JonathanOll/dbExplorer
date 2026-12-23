using DbExplorer.App.ViewModels;
using DbExplorer.Core.Config;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;
using Microsoft.Data.Sqlite;

namespace DbExplorer.App.Tests;

internal sealed class PlainProtector : ISecretProtector
{
    public string Protect(string plain) => "p:" + plain;
    public string Unprotect(string protectedValue) => protectedValue[2..];
}

internal sealed class FakeDialogs : IDialogService
{
    public bool ConnectionDialogResult { get; set; } = true;
    public Action<ConnectionDialogViewModel>? OnConnectionDialog { get; set; }
    public string? PromptResult { get; set; }
    public bool ConfirmResult { get; set; } = true;

    public Task<bool> ShowConnectionDialogAsync(ConnectionDialogViewModel viewModel)
    {
        OnConnectionDialog?.Invoke(viewModel);
        // Like the real dialog: OK validates and builds the result.
        return Task.FromResult(ConnectionDialogResult && viewModel.TryConfirm());
    }

    public Task<string?> PromptTextAsync(string title, string label, string initial) => Task.FromResult(PromptResult);

    public Task<bool> ConfirmAsync(string title, string message) => Task.FromResult(ConfirmResult);

    /// <summary>Every confirmation asked through the request form, in order.</summary>
    public List<ConfirmRequest> ConfirmRequests { get; } = [];

    /// <summary>Answers instead of <see cref="ConfirmResult"/>, to keep a confirmation open.</summary>
    public Func<ConfirmRequest, Task<bool>>? OnConfirm { get; set; }

    public Task<bool> ConfirmAsync(ConfirmRequest request)
    {
        lock (ConfirmRequests) ConfirmRequests.Add(request);
        return OnConfirm?.Invoke(request) ?? Task.FromResult(ConfirmResult);
    }

    // ---- groups ----
    public bool GroupEditorResult { get; set; } = true;
    public Action<GroupEditorViewModel>? OnGroupEditor { get; set; }
    public List<SchemaDiffViewModel> SchemaReports { get; } = [];
    public int? ChooseResult { get; set; }
    public List<IReadOnlyList<string>> ChooseOptions { get; } = [];

    public Task<bool> ShowGroupEditorAsync(GroupEditorViewModel viewModel)
    {
        OnGroupEditor?.Invoke(viewModel);
        // Like the real dialog: OK validates and builds the result.
        return Task.FromResult(GroupEditorResult && viewModel.TryConfirm());
    }

    public Task ShowSchemaDiffAsync(SchemaDiffViewModel viewModel)
    {
        SchemaReports.Add(viewModel);
        return Task.CompletedTask;
    }

    public Task<int?> ChooseAsync(string title, string label, IReadOnlyList<string> options)
    {
        ChooseOptions.Add(options);
        return Task.FromResult(ChooseResult);
    }
}

/// <summary>A document client with canned table names; the listing can be held back or made to fail.</summary>
internal sealed class FakeDocumentClient : IDocumentClient
{
    private int _disposed;

    /// <summary>Completed by default; replace it with a pending one to hold the next listing back.</summary>
    public TaskCompletionSource ListGate { get; set; } = Completed();
    public TaskCompletionSource ListEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public IReadOnlyList<string> Tables { get; set; } = ["orders", "customers"];
    public Exception? ListFailure { get; set; }
    public bool Disposed => Volatile.Read(ref _disposed) != 0;

    public async Task<IReadOnlyList<string>> ListTablesAsync(CancellationToken ct)
    {
        ListEntered.TrySetResult();
        await ListGate.Task.ConfigureAwait(false);
        if (ListFailure is { } failure) throw failure;
        return Tables;
    }

    public List<object> WriteRequests { get; } = [];

    public Task<DocumentWriteResult> PutItemAsync(PutItemRequest request, CancellationToken ct) => Record(request, ct);
    public Task<DocumentWriteResult> UpdateItemAsync(UpdateItemRequest request, CancellationToken ct) => Record(request, ct);
    public Task<DocumentWriteResult> DeleteItemAsync(DeleteItemRequest request, CancellationToken ct) => Record(request, ct);

    /// <summary>Scripted answers in order: a <see cref="DocumentWriteResult"/> is returned, an <see cref="Exception"/> is thrown.</summary>
    public Queue<object> WriteScript { get; } = new();

    /// <summary>Completed by default; replace it with a pending one to hold the next write inside the client.</summary>
    public TaskCompletionSource WriteGate { get; set; } = Completed();
    public TaskCompletionSource WriteEntered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<DocumentWriteResult> Record(object request, CancellationToken ct)
    {
        lock (WriteRequests) WriteRequests.Add(request);
        WriteEntered.TrySetResult();
        await WriteGate.Task.WaitAsync(ct).ConfigureAwait(false);
        object next;
        lock (WriteScript) next = WriteScript.Count > 0 ? WriteScript.Dequeue() : new DocumentWriteResult(WriteOutcome.Done, null, null);
        if (next is Exception failure) throw failure;
        return (DocumentWriteResult)next;
    }

    public Task TestAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Canned descriptions by table name; a table without one answers with a bare partition key.</summary>
    public Dictionary<string, TableDescription> Descriptions { get; } = new(StringComparer.Ordinal);
    public List<string> Described { get; } = [];
    public TaskCompletionSource DescribeGate { get; set; } = Completed();
    public Exception? DescribeFailure { get; set; }

    public async Task<TableDescription> DescribeTableAsync(string table, CancellationToken ct)
    {
        lock (Described) Described.Add(table);
        // Like the SDK: the session's lifetime token ends a held describe when the session closes.
        await DescribeGate.Task.WaitAsync(ct).ConfigureAwait(false);
        if (DescribeFailure is { } failure) throw failure;
        return Descriptions.TryGetValue(table, out var description)
            ? description
            : new TableDescription(table, [new KeyAttribute("id", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST",
                null, null, 0, 0, null, null, "ACTIVE");
    }

    /// <summary>Canned pages by the text of the cursor's first key value; the empty text answers the first page.</summary>
    public Dictionary<string, DocumentPage> Pages { get; } = new(StringComparer.Ordinal);
    public List<DocumentPageRequest> Requests { get; } = [];
    public TaskCompletionSource ReadGate { get; set; } = Completed();
    public Exception? ReadFailure { get; set; }

    /// <summary>Completed when a read reaches the client (replace it to wait for the next one).</summary>
    public TaskCompletionSource ReadEntered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Pages returned by <see cref="ExecutePartiQlAsync"/> in order; an empty queue answers an empty last page.</summary>
    public Queue<PartiQlPage> PartiQlPages { get; } = new();
    public List<PartiQlRequest> PartiQlRequests { get; } = [];
    public Exception? PartiQlFailure { get; set; }

    public Task<PartiQlPage> ExecutePartiQlAsync(PartiQlRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (PartiQlRequests) PartiQlRequests.Add(request);
        if (PartiQlFailure is { } failure) throw failure;
        return Task.FromResult(PartiQlPages.Count > 0 ? PartiQlPages.Dequeue() : new PartiQlPage([], null, null));
    }

    /// <summary>Runs inside each page request, before it answers (a test cancels from here).</summary>
    public Action? OnRead { get; set; }

    public async Task<DocumentPage> ReadPageAsync(DocumentPageRequest request, CancellationToken ct)
    {
        lock (Requests) Requests.Add(request);
        OnRead?.Invoke();
        ReadEntered.TrySetResult();
        await ReadGate.Task.ConfigureAwait(false);
        if (ReadFailure is { } failure) throw failure;
        var key = CursorKey(request.Cursor);
        return Pages.TryGetValue(key, out var page) ? page : new DocumentPage([], null, 0, null);
    }

    /// <summary>The key a test files a page under: the text of the cursor's first value, empty for no cursor.</summary>
    public static string CursorKey(DocumentCursor? cursor) => cursor is null
        ? ""
        : DocumentValueFormat.ToJson(cursor.LastKey[0].Value, indented: false).Trim('"');

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);

    private static TaskCompletionSource Completed()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gate.SetResult();
        return gate;
    }
}

/// <summary>A document driver that hands out <see cref="FakeDocumentClient"/>s and keeps them for the asserts.</summary>
internal sealed class FakeDocumentDriver : IDocumentDriver
{
    private readonly object _lock = new();
    private readonly List<FakeDocumentClient> _clients = [];

    /// <summary>Builds each new client; defaults to one that answers at once.</summary>
    public Func<FakeDocumentClient> NewClient { get; set; } = () => new FakeDocumentClient();

    public IReadOnlyList<FakeDocumentClient> Clients
    {
        get { lock (_lock) return [.. _clients]; }
    }

    public DbKind Kind => DbKind.DynamoDb;

    public IDocumentClient CreateClient(ConnectionConfig config, string? plainSecret)
    {
        var client = NewClient();
        lock (_lock) _clients.Add(client);
        return client;
    }
}

/// <summary>A temp config dir with a real ConfigStore, SessionManager and tree view model.</summary>
internal sealed class TreeFixture : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "dbx-app-tests-" + Guid.NewGuid().ToString("N"));
    public string DBeaverDir => Path.Combine(Dir, "dbeaver");
    public string ConfigPath => Path.Combine(Dir, "config.json");
    public PlainProtector Protector { get; } = new();
    public ConfigStore Store { get; }
    public MetadataCache Cache { get; }
    public SessionManager Sessions { get; }
    public StatusModel Status { get; } = new();
    public FakeDialogs Dialogs { get; } = new();

    public TreeFixture() : this(null)
    {
    }

    /// <param name="documentDrivers">The document drivers of the session manager (fakes, so no test reaches AWS).</param>
    public TreeFixture(Func<DbKind, IDocumentDriver>? documentDrivers)
    {
        Directory.CreateDirectory(Dir);
        Store = new ConfigStore(ConfigPath, Protector);
        Cache = new MetadataCache(Path.Combine(Dir, "cache"));
        Sessions = new SessionManager(Store, Cache, Protector, documentDrivers: documentDrivers);
    }

    public ConnectionTreeViewModel CreateTree(AppConfig config) =>
        new(Store, config, Sessions, Status, Dialogs, DBeaverDir);

    public string CreateSqliteFile(string name = "test.db")
    {
        var file = Path.Combine(Dir, name);
        using (var c = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE users (id INTEGER PRIMARY KEY, name TEXT); CREATE VIEW v_users AS SELECT * FROM users;";
            cmd.ExecuteNonQuery();
        }

        return file;
    }

    /// <summary>A SQLite file with the given schema script (e.g. to make group members that differ).</summary>
    public string CreateSqliteFileWith(string name, string sql)
    {
        var file = Path.Combine(Dir, name);
        using var c = new SqliteConnection($"Data Source={file};Pooling=False");
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
        return file;
    }

    public static ConnectionConfig Conn(string name, string? folder = null, string database = "x.db", DbKind kind = DbKind.Sqlite) =>
        new(Guid.NewGuid(), name, kind, folder, kind == DbKind.Sqlite ? null : "localhost", null, database, null, null, false, false, false);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        // A cancelled script run may still be releasing its connection on a pool thread (the tab returns at once on cancel):
        // give it a moment instead of failing the test in its teardown.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 200)
            {
                Thread.Sleep(50);
            }
        }
    }
}

