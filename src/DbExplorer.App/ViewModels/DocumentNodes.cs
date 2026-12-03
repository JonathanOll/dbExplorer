using DbExplorer.Core.Documents;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>The "Tables" node of a document connection: a count, and the table nodes created on first expansion.</summary>
public sealed class DocumentTablesNodeViewModel : TreeNodeViewModel
{
    public DocumentTablesNodeViewModel(int tableCount, Func<IReadOnlyList<TreeNodeViewModel>> tables)
    {
        TableCount = tableCount;
        SetLazyChildren(tables);
    }

    public override string Title => "Tables";

    public int TableCount { get; }
}

/// <summary>
/// One table of a document connection. Its "Keys" and "Indexes" nodes are created on first expansion; nothing is described
/// before one of them is expanded.
/// </summary>
public sealed class DocumentTableNodeViewModel : TreeNodeViewModel
{
    public DocumentTableNodeViewModel(DocumentSession session, string name, StatusModel? status = null)
    {
        Session = session;
        Name = name;
        SetLazyChildren(() => [new DocumentKeysNodeViewModel(session, name, status), new DocumentIndexesNodeViewModel(session, name, status)]);
    }

    public DocumentSession Session { get; }
    public string Name { get; }
    public override string Title => Name;
}

/// <summary>
/// A node of a table whose content comes from the table's description ("Keys", "Indexes"): the load runs on first
/// expansion, through the session's cache, so the two siblings cost one request. A failed or cancelled load says so in a
/// child row, and collapsing then expanding retries.
/// </summary>
public abstract class DocumentDescribedNodeViewModel : TreeNodeViewModel
{
    private readonly DocumentSession _session;
    private readonly string _table;
    private readonly StatusModel? _status;
    private bool _loaded;
    private Task? _loading;

    protected DocumentDescribedNodeViewModel(DocumentSession session, string table, StatusModel? status)
    {
        _session = session;
        _table = table;
        _status = status;
        SetChildren([new PlaceholderNodeViewModel()]);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsExpanded) && IsExpanded) _ = LoadAsync();
        };
    }

    /// <summary>Resource key of the node's icon (Styles/Icons.axaml).</summary>
    public abstract string IconKey { get; }

    /// <summary>What the node lists once the table is described; never empty (an empty list is a message).</summary>
    protected abstract IReadOnlyList<TreeNodeViewModel> Build(TableDescription description);

    /// <summary>The message standing where the list is empty.</summary>
    protected abstract string EmptyText { get; }

    /// <summary>Describes the table (once) and lists the result. Never throws.</summary>
    public Task LoadAsync()
    {
        if (_loaded) return Task.CompletedTask;
        return _loading is { IsCompleted: false } running ? running : _loading = LoadCoreAsync();
    }

    private async Task LoadCoreAsync()
    {
        SetChildren([new PlaceholderNodeViewModel()]);
        using var cts = new CancellationTokenSource();
        using var busy = _status?.Busy($"Reading the description of {_table}…", () => cts.Cancel());
        try
        {
            var description = await _session.DescribeAsync(_table, cts.Token);
            var nodes = Build(description);
            _loaded = true;
            SetChildren(nodes.Count > 0 ? nodes : [new MessageNodeViewModel(EmptyText)]);
        }
        catch (OperationCanceledException)
        {
            SetChildren([new MessageNodeViewModel("Cancelled: collapse and expand to retry")]);
        }
        catch (ObjectDisposedException)
        {
            // The connection was closed while this node was open: the node is already out of the tree.
            SetChildren([new MessageNodeViewModel("The connection is closed")]);
        }
        catch (Exception e)
        {
            var reason = ErrorText.Describe(e);
            SetChildren([new MessageNodeViewModel($"Cannot read: {reason}")]);
            _status?.Error($"Cannot read {Title.ToLowerInvariant()} of {_table}: {reason.TrimEnd('.')}. Collapse and expand to retry.");
        }
    }
}

/// <summary>The "Keys" node of a table: its partition key, then its sort key.</summary>
public sealed class DocumentKeysNodeViewModel(DocumentSession session, string table, StatusModel? status = null)
    : DocumentDescribedNodeViewModel(session, table, status)
{
    public override string Title => "Keys";
    public override string IconKey => "IconKey";
    protected override string EmptyText => "No keys";

    protected override IReadOnlyList<TreeNodeViewModel> Build(TableDescription description) =>
        description.Keys.OrderBy(k => k.Role).Select(k => (TreeNodeViewModel)new DocumentKeyNodeViewModel(k)).ToList();
}

/// <summary>The "Indexes" node of a table: its global and local secondary indexes.</summary>
public sealed class DocumentIndexesNodeViewModel(DocumentSession session, string table, StatusModel? status = null)
    : DocumentDescribedNodeViewModel(session, table, status)
{
    public override string Title => "Indexes";
    public override string IconKey => "IconIndex";
    protected override string EmptyText => "No indexes";

    protected override IReadOnlyList<TreeNodeViewModel> Build(TableDescription description) =>
        description.Indexes.Select(i => (TreeNodeViewModel)new DocumentIndexNodeViewModel(i)).ToList();
}

/// <summary>A key attribute of a table or index: "pk (S)". No command yet.</summary>
public sealed class DocumentKeyNodeViewModel(KeyAttribute key) : TreeNodeViewModel
{
    public KeyAttribute Key { get; } = key;
    public override string Title => DocumentKeyText.Of(Key);
    public string IconKey => "IconKey";
}

/// <summary>A secondary index: "gsi1 · global · gk (S), gs (N) · ALL" (name, kind, keys, projection). No command yet.</summary>
public sealed class DocumentIndexNodeViewModel(IndexDescription index) : TreeNodeViewModel
{
    public IndexDescription Index { get; } = index;
    public override string Title =>
        $"{Index.Name} · {Index.Kind.ToString().ToLowerInvariant()} · {string.Join(", ", Index.Keys.OrderBy(k => k.Role).Select(DocumentKeyText.Of))} · {Index.Projection}";
    public string IconKey => "IconIndex";
}

internal static class DocumentKeyText
{
    public static string Of(KeyAttribute key) => $"{key.Name} ({key.Type})";
}
