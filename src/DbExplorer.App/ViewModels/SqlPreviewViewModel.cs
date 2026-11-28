namespace DbExplorer.App.ViewModels;

/// <summary>One statement of the preview: its verb (UPDATE, DELETE, INSERT...) tells the user at a glance what kind of change it is.</summary>
public sealed record StatementItem(string Sql)
{
    /// <summary>The leading keyword in capitals; a statement the preview does not recognise is shown as SQL.</summary>
    public string Kind { get; } = KindOf(Sql);

    public bool IsUpdate => Kind == "UPDATE";
    public bool IsDelete => Kind == "DELETE";
    public bool IsInsert => Kind == "INSERT";

    private static string KindOf(string sql)
    {
        var span = sql.AsSpan().TrimStart();
        var end = 0;
        while (end < span.Length && char.IsLetter(span[end])) end++;
        return end == 0 ? "SQL" : span[..end].ToString().ToUpperInvariant();
    }
}

/// <summary>What the "Review changes" dialog shows: the statements a save would run, their count and kinds, and where.</summary>
public sealed class SqlPreviewViewModel
{
    public SqlPreviewViewModel(IReadOnlyList<string> statements, string target)
    {
        Statements = statements;
        Target = target;
        Items = [.. statements.Select(s => new StatementItem(s))];
    }

    public IReadOnlyList<string> Statements { get; }

    public IReadOnlyList<StatementItem> Items { get; }

    /// <summary>The connection the statements run on (named once, in the subtitle).</summary>
    public string Target { get; }

    public string WindowTitle => $"Review changes · {Target}";

    /// <summary><c>4 statements (2 updates, 1 delete, 1 insert) will run on Shop</c>: count, kinds and target in one line.</summary>
    public string Summary
    {
        get
        {
            var count = Items.Count == 1 ? "1 statement" : $"{Items.Count} statements";
            var kinds = string.Join(", ", new[]
            {
                Count("DELETE", "delete", "deletes"), Count("UPDATE", "update", "updates"), Count("INSERT", "insert", "inserts"),
            }.Where(t => t is not null));
            return kinds.Length == 0 ? $"{count} will run on {Target}" : $"{count} ({kinds}) will run on {Target}";
        }
    }

    /// <summary>All the statements, one per line, as Copy SQL puts them on the clipboard.</summary>
    public string CopyText => string.Join(Environment.NewLine, Statements);

    private string? Count(string kind, string one, string many)
    {
        var n = Items.Count(i => i.Kind == kind);
        return n == 0 ? null : n == 1 ? $"1 {one}" : $"{n} {many}";
    }
}
