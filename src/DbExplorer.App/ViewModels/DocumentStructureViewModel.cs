using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Documents;

namespace DbExplorer.App.ViewModels;

/// <summary>One line of a Structure section; an empty <paramref name="Label"/> means the text stands alone.</summary>
public sealed record DocumentStructureRow(string Label, string Text);

public sealed record DocumentStructureSection(string Title, IReadOnlyList<DocumentStructureRow> Rows);

/// <summary>
/// The Structure sub-tab of a document table: what the tab's cached describe says, as plain text. It never describes by
/// itself; Reload runs the tab's F5 (describe again and read page 1).
/// </summary>
public sealed partial class DocumentStructureViewModel
{
    public const string EstimateNote = "(refreshed by AWS about every 6 hours)";

    private readonly Func<Task>? _reload;

    /// <param name="error">The stage message of the describe that failed, shown while there is no description.</param>
    /// <param name="reload">The tab's refresh; null in a structure that cannot reload (nothing happens).</param>
    public DocumentStructureViewModel(TableDescription? description, string? error, Func<Task>? reload = null)
    {
        _reload = reload;
        Error = error;
        Sections = description is null ? [] : Build(description);
    }

    /// <summary>Nothing described yet: true until the tab's first describe lands.</summary>
    public bool Empty => Sections.Count == 0;

    public string? Error { get; }

    public bool HasError => Error is not null;

    /// <summary>No description and no error: the tab has not described the table yet.</summary>
    public bool ShowNotDescribed => Empty && Error is null;

    public IReadOnlyList<DocumentStructureSection> Sections { get; }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Reload() => _reload?.Invoke() ?? Task.CompletedTask;

    private static IReadOnlyList<DocumentStructureSection> Build(TableDescription d) =>
    [
        new("Table", [new("Name", d.Name), new("Status", d.Status)]),
        new("Keys", d.Keys.OrderBy(k => k.Role).Select(k => new DocumentStructureRow("", $"{DocumentKeyText.Of(k)} · {Role(k.Role)}")).ToList()),
        new("Indexes", d.Indexes.Count == 0 ? [new("", "None")] : d.Indexes.Select(IndexRow).ToList()),
        new("Capacity", [new("", Capacity(d))]),
        new("Items and size",
        [
            new("Items", d.ItemCount is { } count ? $"about {Number(count)} {EstimateNote}" : "unknown"),
            new("Size", d.SizeBytes is { } size ? $"{Number(size)} bytes ({ScanGuard.FormatBytes(size)})" : "unknown"),
        ]),
        new("Stream and TTL", [new("Stream", d.StreamView ?? "Off"), new("TTL", d.TtlAttribute ?? "Off")]),
    ];

    private static DocumentStructureRow IndexRow(IndexDescription index)
    {
        List<string> parts =
        [
            index.Kind.ToString().ToLowerInvariant(),
            string.Join(", ", index.Keys.OrderBy(k => k.Role).Select(DocumentKeyText.Of)),
            index.Projection,
        ];
        // An index's own count and size are absent until AWS computes them: said only when known.
        if (index.ItemCount is { } count) parts.Add($"about {Number(count)} {(count == 1 ? "item" : "items")}");
        if (index.SizeBytes is { } size) parts.Add(ScanGuard.FormatBytes(size));
        return new DocumentStructureRow(index.Name, string.Join(" · ", parts));
    }

    private static string Capacity(TableDescription d) =>
        string.Equals(d.BillingMode, "PROVISIONED", StringComparison.Ordinal)
            ? $"Provisioned: {Units(d.ReadCapacityUnits)} RCU / {Units(d.WriteCapacityUnits)} WCU"
            : "On demand";

    private static string Units(long? units) => units is { } u ? Number(u) : "?";

    private static string Role(KeyRole role) => role == KeyRole.Partition ? "partition" : "sort";

    private static string Number(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
}
