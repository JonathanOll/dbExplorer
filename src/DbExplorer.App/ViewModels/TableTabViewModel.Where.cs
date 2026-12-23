using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

public sealed partial class TableTabViewModel
{
    /// <summary>
    /// What can be typed at <paramref name="caret"/> in the WHERE box: the script editor's completion, asked as if the
    /// condition ended a SELECT of this table. Only what is already loaded is offered; positions are those of the box.
    /// </summary>
    public IReadOnlyList<CompletionItem> CompleteWhere(string text, int caret)
    {
        if (Info is not { } info) return [];
        var head = $"SELECT * FROM {_session.Driver.QuoteTable(Table)} WHERE ";
        var tables = _session.Schema.Where(t => t.Ref != info.Ref).Prepend(info).ToList();
        return SqlCompletion.Complete(head + text, head.Length + caret, new TableListSchema(tables), Connection.Kind)
            .Where(i => i.Kind != CompletionKind.Expansion && i.ReplaceStart >= head.Length)
            .Select(i => i with { ReplaceStart = i.ReplaceStart - head.Length })
            .ToList();
    }
}
