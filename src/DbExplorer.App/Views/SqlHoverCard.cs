using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// The hover card of the SQL editor: what the name under the pointer is (a table with its columns, a column with its type and
/// keys, an alias, a CTE, a function's signature), and the error of a failed statement when the pointer is on its underline.
/// The same card as the completion's detail pane (<c>cmpDocCard</c>), styled by <c>SqlHoverStyles.axaml</c>.
/// </summary>
internal static class SqlHoverCard
{
    /// <summary>How many columns a table's card lists before "… N more".</summary>
    public const int MaxColumns = 12;

    /// <summary>The card, or null when there is nothing to tell.</summary>
    public static Control? Build(SqlSymbol? symbol, string? error)
    {
        if (symbol is null && error is null) return null;
        var panel = new StackPanel();
        panel.Classes.Add("cmpDoc");
        if (error is not null)
        {
            var line = new DockPanel();
            line.Classes.Add("hoverError");
            var icon = Icon("IconError");
            DockPanel.SetDock(icon, Dock.Left);
            line.Children.Add(icon);
            line.Children.Add(new TextBlock { Text = error });
            panel.Children.Add(line);
        }
        if (symbol is not null)
        {
            if (error is not null) panel.Children.Add(new Border { Classes = { "hoverRule" } });
            AddSymbol(panel, symbol);
        }
        var card = new Border { Child = panel };
        card.Classes.Add("cmpDocCard");
        card.Classes.Add("hoverCard");
        return card;
    }

    private static void AddSymbol(StackPanel panel, SqlSymbol symbol)
    {
        switch (symbol)
        {
            case { Kind: SqlSymbolKind.Table or SqlSymbolKind.View, Table: { } table }:
                Title(panel, table.IsView ? "IconView" : "IconTable", table.Ref.ToString(), table.IsView ? "view" : "table");
                Body(panel, Count(table.Columns.Count, "column"));
                Columns(panel, table);
                Hint(panel, table.IsView ? "Ctrl+click: open its data. F12: open its definition" : "F12 or Ctrl+click: open its data");
                break;
            case { Kind: SqlSymbolKind.Column, Table: { } owner, Column: { } column }:
                Title(panel, column.IsPrimaryKey ? "IconKey" : "IconColumn", column.Name, "column");
                // No type text means the type is unknown (names read from the cache): say nothing about it or nullability.
                var lines = new List<string>();
                if (column.DataType.Length > 0) lines.Add(column.DataType + " · " + (column.Nullable ? "nullable" : "not null"));
                if (column.IsPrimaryKey) lines.Add("primary key");
                if (Reference(owner, column.Name) is { } target) lines.Add("references " + target);
                lines.Add((symbol.IsVirtual ? "of " : "in ") + owner.Ref);
                Body(panel, string.Join("\n", lines));
                if (!symbol.IsVirtual) Hint(panel, "F12 or Ctrl+click: open its table");
                break;
            case { Kind: SqlSymbolKind.Alias }:
                Title(panel, "IconLink", symbol.Name, "alias");
                Body(panel, symbol.Table is { } aliased
                    ? $"alias of {aliased.Ref} · {Count(aliased.Columns.Count, "column")}"
                    : "alias of an unknown table");
                if (symbol.Table is { } t && t.Columns.Count > 0) Columns(panel, t);
                Hint(panel, "F12 or Ctrl+click: go to its declaration");
                break;
            case { Kind: SqlSymbolKind.Cte }:
                Title(panel, "IconTable", symbol.Name, "CTE");
                Body(panel, "common table expression · " + Count(symbol.Table?.Columns.Count ?? 0, "column"));
                if (symbol.Table is { } cte && cte.Columns.Count > 0) Columns(panel, cte);
                Hint(panel, "F12 or Ctrl+click: go to its declaration");
                break;
            case { Kind: SqlSymbolKind.Routine, Routine: { } routine }:
                Title(panel, "IconFunction", routine.Ref + (routine.Arguments is { } args ? $"({args})" : ""),
                    routine.Kind == RoutineKind.Procedure ? "procedure" : "function");
                Hint(panel, "F12 or Ctrl+click: open its definition");
                break;
            default:   // a built-in function
                Title(panel, "IconFunction", symbol.Signature ?? symbol.Name.ToUpperInvariant() + "(…)", "function");
                Body(panel, symbol.Doc ?? "Built-in function.");
                break;
        }
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static string? Reference(TableInfo table, string column)
    {
        foreach (var fk in table.ForeignKeys)
            for (var i = 0; i < fk.Columns.Count && i < fk.RefColumns.Count; i++)
                if (string.Equals(fk.Columns[i], column, StringComparison.OrdinalIgnoreCase)) return $"{fk.RefTable}.{fk.RefColumns[i]}";
        return null;
    }

    private static void Title(StackPanel panel, string icon, string text, string kind)
    {
        var row = new DockPanel();
        row.Classes.Add("hoverTitle");
        var glyph = Icon(icon);
        DockPanel.SetDock(glyph, Dock.Left);
        row.Children.Add(glyph);
        var badge = new TextBlock { Text = kind };
        badge.Classes.Add("hoverKind");
        DockPanel.SetDock(badge, Dock.Right);
        row.Children.Add(badge);
        var title = new TextBlock { Text = text };
        title.Classes.Add("cmpDocTitle");
        row.Children.Add(title);
        panel.Children.Add(row);
    }

    private static void Body(StackPanel panel, string text)
    {
        var body = new TextBlock { Text = text };
        body.Classes.Add("cmpDocBody");
        panel.Children.Add(body);
    }

    private static void Hint(StackPanel panel, string text)
    {
        var hint = new TextBlock { Text = text };
        hint.Classes.Add("hoverHint");
        panel.Children.Add(hint);
    }

    /// <summary>Name, type and foreign-key target of the first columns, the key ones marked by the key icon.</summary>
    private static void Columns(StackPanel panel, TableInfo table)
    {
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,Auto,Auto,*") };
        grid.Classes.Add("hoverColumns");
        var shown = table.Columns.Take(MaxColumns).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var c = shown[i];
            if (c.IsPrimaryKey) Cell(grid, Icon("IconKey"), i, 0);
            Cell(grid, Text(c.Name, "hoverName"), i, 1);
            if (c.DataType.Length > 0) Cell(grid, Text(c.DataType, "hoverType"), i, 2);
            if (Reference(table, c.Name) is { } target) Cell(grid, Text("→ " + target, "hoverRef"), i, 3);
        }
        panel.Children.Add(grid);
        if (table.Columns.Count > MaxColumns) Body(panel, $"… {table.Columns.Count - MaxColumns} more");
    }

    private static void Cell(Grid grid, Control control, int row, int column)
    {
        Grid.SetRow(control, row);
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private static TextBlock Text(string text, string style)
    {
        var block = new TextBlock { Text = text };
        block.Classes.Add(style);
        return block;
    }

    private static PathIcon Icon(string key)
    {
        var icon = new PathIcon
        {
            Data = Avalonia.Application.Current?.TryGetResource(key, null, out var value) == true ? value as Geometry : null,
            VerticalAlignment = VerticalAlignment.Center,
        };
        icon.Classes.Add("hoverIcon");
        icon.Classes.Add(key switch { "IconKey" => "key", "IconTable" => "table", "IconView" => "view", "IconError" => "error", _ => "plain" });
        return icon;
    }
}
