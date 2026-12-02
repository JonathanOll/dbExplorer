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

/// <summary>One table of a document connection. Phase 1 only lists it: it has no children and opens nothing.</summary>
public sealed class DocumentTableNodeViewModel(DocumentSession session, string name) : TreeNodeViewModel
{
    public DocumentSession Session { get; } = session;
    public string Name { get; } = name;
    public override string Title => Name;
}
