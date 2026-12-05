using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

public abstract partial class TreeNodeViewModel : ObservableObject
{
    private Func<IReadOnlyList<TreeNodeViewModel>>? _lazyChildren;

    [ObservableProperty] private bool _isExpanded;

    /// <summary>False while the navigator filter hides the node (the container is collapsed, the node stays in the tree).</summary>
    [ObservableProperty] private bool _isShown = true;

    public abstract string Title { get; }

    [ObservableProperty] private ObservableCollection<TreeNodeViewModel> _children = new();

    /// <summary>True while the real children have not been created yet (a placeholder stands in for them).</summary>
    public bool HasUnrealizedChildren => _lazyChildren is not null;

    /// <summary>
    /// Shows a placeholder child (so the expander appears) and builds the real children only when the node is
    /// first expanded; thousands of tables must not become thousands of view models up front.
    /// </summary>
    public void SetLazyChildren(Func<IReadOnlyList<TreeNodeViewModel>> factory)
    {
        _lazyChildren = factory;
        Children = new ObservableCollection<TreeNodeViewModel> { new PlaceholderNodeViewModel() };
        if (IsExpanded) RealizeChildren();
    }

    /// <summary>Replaces the children in one assignment so a large list raises a single reset.</summary>
    public void SetChildren(IEnumerable<TreeNodeViewModel> nodes)
    {
        _lazyChildren = null;
        Children = new ObservableCollection<TreeNodeViewModel>(nodes);
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value) RealizeChildren();
    }

    /// <summary>Creates the real children now when they are still lazy (the navigator filter searches them).</summary>
    public void RealizeChildren()
    {
        if (_lazyChildren is not { } factory) return;
        _lazyChildren = null;
        Children = new ObservableCollection<TreeNodeViewModel>(factory());
    }
}

/// <summary>Stand-in child of a node whose children are created on first expansion.</summary>
public sealed class PlaceholderNodeViewModel : TreeNodeViewModel
{
    public override string Title => "Loading…";
}

public sealed partial class FolderNodeViewModel : TreeNodeViewModel
{
    private List<ConnectionNodeViewModel> _watched = [];

    /// <summary>False for the first folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoveUpTip))]
    private bool _canMoveUp;

    /// <summary>False for the last folder.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MoveDownTip))]
    private bool _canMoveDown;

    /// <summary>Why "Move up" is disabled; null (no tooltip) when it is enabled.</summary>
    public string? MoveUpTip => CanMoveUp ? null : "This folder is already the first one.";

    /// <summary>Why "Move down" is disabled; null (no tooltip) when it is enabled.</summary>
    public string? MoveDownTip => CanMoveDown ? null : "This folder is already the last one.";

    public FolderNodeViewModel(string name)
    {
        Name = name;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsExpanded)) OnPropertyChanged(nameof(CountText));
        };
    }

    public string Name { get; }
    public override string Title => Name;

    /// <summary>How many connections of the folder are connected.</summary>
    public int ConnectedCount => Children.OfType<ConnectionNodeViewModel>().Count(c => c.IsConnected);

    /// <summary>"(3)", or "(3 · 1 connected)" while the folder is collapsed and something in it is connected.</summary>
    public string CountText => !IsExpanded && ConnectedCount > 0 ? $"({Children.Count} · {ConnectedCount} connected)" : $"({Children.Count})";

    /// <summary>Follows the connection state of the current children (call after they were replaced).</summary>
    public void WatchChildren()
    {
        foreach (var old in _watched) old.PropertyChanged -= OnChildChanged;
        _watched = Children.OfType<ConnectionNodeViewModel>().ToList();
        foreach (var child in _watched) child.PropertyChanged += OnChildChanged;
        OnPropertyChanged(nameof(ConnectedCount));
        OnPropertyChanged(nameof(CountText));
    }

    private void OnChildChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ConnectionNodeViewModel.IsConnected)) return;
        OnPropertyChanged(nameof(ConnectedCount));
        OnPropertyChanged(nameof(CountText));
    }

    /// <summary>Owner whose commands the context menu binds to.</summary>
    public ConnectionTreeViewModel? Tree { get; set; }
}

public enum ConnectionState { Disconnected, Connecting, Connected, Failed }

public sealed partial class ConnectionNodeViewModel(ConnectionConfig config) : TreeNodeViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(IsReadOnly), nameof(ConnectionEnvironment), nameof(Tooltip))]
    [NotifyPropertyChangedFor(nameof(Capabilities), nameof(NoScriptsTip), nameof(NoNewScriptTip), nameof(NewScriptLabel), nameof(NoDiagramTip), nameof(NoGroupsTip), nameof(NoTablePickerTip))]
    private ConnectionConfig _config = config;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnecting), nameof(IsConnected), nameof(HasError), nameof(IsDisconnected), nameof(StateText), nameof(Tooltip))]
    private ConnectionState _state;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Tooltip), nameof(StateText))]
    private string? _errorMessage;

    public override string Title => Config.Name;

    /// <summary>What the engine offers: the context menu dims the relational commands of a document connection.</summary>
    public EngineCapabilities Capabilities => EngineCapabilities.For(Config.Kind);

    /// <summary>Why "New SQL script" is disabled; null (no tooltip) when it is enabled.</summary>
    public string? NoScriptsTip => Capabilities.HasSqlScripts ? null : NotAvailableTip(Config.Kind);

    /// <summary>Why "New script" is disabled (neither SQL nor PartiQL scripts); null when it is enabled. Upgrade keeps <see cref="NoScriptsTip"/>.</summary>
    public string? NoNewScriptTip => Capabilities.HasSqlScripts || Capabilities.HasPartiQl ? null : NotAvailableTip(Config.Kind);

    /// <summary>The "New script" entry of this connection: a PartiQL-only engine says so.</summary>
    public string NewScriptLabel => ScriptLabelFor(Capabilities);

    /// <summary>"New SQL script", or "New PartiQL script" for an engine with PartiQL and no SQL.</summary>
    public static string ScriptLabelFor(EngineCapabilities caps) => caps.HasPartiQl && !caps.HasSqlScripts ? "New PartiQL script" : "New SQL script";

    /// <summary>Why "Go to table…" is disabled; null (no tooltip) when it is enabled.</summary>
    public string? NoTablePickerTip => Capabilities.HasTableTabs ? null : NotAvailableTip(Config.Kind);

    /// <summary>Why "ER diagram" is disabled; null (no tooltip) when it is enabled.</summary>
    public string? NoDiagramTip => Capabilities.HasDiagrams ? null : NoDiagramTipFor(Config.Kind);

    /// <summary>Why "Add to group…" is disabled; null (no tooltip) when it is enabled.</summary>
    public string? NoGroupsTip => Capabilities.HasGroups ? null : NotAvailableTip(Config.Kind);

    /// <summary>The refusal of a relational command on an engine without it: "Not available for DynamoDB."</summary>
    public static string NotAvailableTip(DbKind kind) => $"Not available for {kind.ShortName()}.";

    /// <summary>The refusal of the ER diagram on an engine without foreign keys: "No foreign keys in DynamoDB."</summary>
    public static string NoDiagramTipFor(DbKind kind) => $"No foreign keys in {kind.ShortName()}.";

    // The texts below are the single source of every "why is this off" of a document connection (palette, menus, welcome
    // cards, search, the document tab). Each is shown only where the matching capability is false.

    /// <summary>Plans and statistics on an engine without them: "DynamoDB provides no execution plan."</summary>
    public static string NoPlanTipFor(DbKind kind) => $"{kind.ShortName()} provides no execution plan.";

    /// <summary>SQL INSERT / UPDATE export and copy on an engine without SQL: "Not available for DynamoDB. Export as JSON or CSV."</summary>
    public static string NoSqlExportTipFor(DbKind kind) => $"{NotAvailableTip(kind)} Export as JSON or CSV.";

    /// <summary>Why the staged-edit entries (add row, save, revert) are off on a document table: its items are saved one at a time.</summary>
    public static string ItemEditorTipFor(DbKind kind) => $"{kind.ShortName()} items are saved one at a time from the item editor.";

    /// <summary>The data search on an engine whose only way to look at every value is a billed full Scan.</summary>
    public const string NoDataSearchTip = "Would require a full Scan of every table.";

    /// <summary>Owner whose commands the context menu binds to.</summary>
    public ConnectionTreeViewModel? Tree { get; set; }
    public bool IsReadOnly => Config.ReadOnly;
    public DbEnvironment ConnectionEnvironment => Config.Environment;
    public bool IsConnecting => State == ConnectionState.Connecting;
    public bool IsConnected => State == ConnectionState.Connected;
    public bool HasError => State == ConnectionState.Failed;
    public bool IsDisconnected => State == ConnectionState.Disconnected;

    /// <summary>The state in words (tooltips, screen readers): "Connected", "Connecting…", "Failed: reason" or "Not connected".</summary>
    public string StateText => State switch
    {
        ConnectionState.Connected => "Connected",
        ConnectionState.Connecting => "Connecting…",
        ConnectionState.Failed => string.IsNullOrWhiteSpace(ErrorMessage) ? "Failed" : $"Failed: {ErrorMessage}",
        _ => "Not connected",
    };

    /// <summary>Row tooltip: name, engine and target, state, read-only. Never the password.</summary>
    public string Tooltip
    {
        get
        {
            var lines = new List<string> { Config.Name, $"{Config.Kind.Display()} · {Target(Config)}", StateText };
            if (Config.Environment != DbEnvironment.None) lines.Add($"Environment: {Config.Environment.Label()}");
            // An engine without scripts has nothing that "refuses writes": the plain word is the whole truth.
            if (Config.ReadOnly) lines.Add(Capabilities.HasSqlScripts ? "Read-only: no editing, scripts refuse writes" : "Read-only");
            if (HasError) lines.Add("Double-click to retry");
            return string.Join(Environment.NewLine, lines);
        }
    }

    private static string Target(ConnectionConfig c)
    {
        if (EngineCapabilities.For(c.Kind).IsDocument) return DocumentTarget(c);
        if (c.Kind == DbKind.Sqlite) return c.Database;
        var host = string.IsNullOrWhiteSpace(c.Host) ? "localhost" : c.Host;
        var port = c.Port is { } p ? $":{p}" : "";
        var user = string.IsNullOrWhiteSpace(c.User) ? "" : $" · {c.User}";
        return $"{host}{port}/{c.Database}{user}";
    }

    /// <summary>"eu-west-3 · profile dev-sso", "us-east-1 · AKIA…" or "http://127.0.0.1:8000": where and as whom, never a secret.</summary>
    private static string DocumentTarget(ConnectionConfig c)
    {
        var aws = c.Aws;
        var where = !string.IsNullOrWhiteSpace(aws?.Endpoint) ? aws.Endpoint : aws?.Region;
        var who = aws?.Auth switch
        {
            // A profile source without a name is incomplete (the dialog requires one): print nothing rather than guess.
            AwsAuthKind.Profile when !string.IsNullOrWhiteSpace(aws.Profile) => $"profile {aws.Profile}",
            AwsAuthKind.AccessKeys when !string.IsNullOrWhiteSpace(c.User) => c.User,
            _ => null,
        };
        // An empty region (the profile's own) leaves no dangling separator.
        return string.Join(" · ", new[] { where, who }.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    public string ChipColor => ConnectionPalette.ColorFor(Config.Id);
}

public sealed class SchemaNodeViewModel : TreeNodeViewModel
{
    private readonly string _name;

    /// <summary>Table nodes are created when the schema node is first expanded.</summary>
    public SchemaNodeViewModel(string name, int tableCount, Func<IReadOnlyList<TreeNodeViewModel>> tables)
    {
        _name = name;
        TableCount = tableCount;
        SetLazyChildren(tables);
    }

    public int TableCount { get; }

    public override string Title => _name;
}

public sealed class TableNodeViewModel(Session session, TableInfo table) : TreeNodeViewModel
{
    public Session Session { get; } = session;
    public TableInfo Table { get; } = table;
    public override string Title => Table.Ref.Name;
    public bool IsView => Table.IsView;
    public string Badge => Table.IsView ? "V" : "T";
}



