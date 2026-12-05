using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Documents;

namespace DbExplorer.App.ViewModels;

/// <summary>One line of a Structure section; an empty <paramref name="Label"/> means the text stands alone.</summary>
/// <param name="CopyText">When set, the row shows a copy button for this text.</param>
/// <param name="Dim">A note rather than a value.</param>
public sealed record DocumentStructureRow(string Label, string Text, string? CopyText = null, bool Dim = false);

public sealed record DocumentStructureSection(string Title, IReadOnlyList<DocumentStructureRow> Rows);

/// <summary>
/// The Structure sub-tab of a document table: what the tab's cached describe says, as plain text. It never describes by
/// itself; Reload runs the tab's F5 (describe again and read page 1).
/// </summary>
public sealed partial class DocumentStructureViewModel
{
    public const string EstimateNote = "(refreshed by AWS about every 6 hours)";

    public const string SampleFootnote = "Not the whole table: an attribute missing here may exist in other items.";
    public const string EmptySampleText = "The table is empty.";
    public const string SampleButtonText = "Sample 50 items";

    /// <summary>Why the sample asks for no confirmation: it is one ordinary page.</summary>
    public const string SampleTooltip = "Reads 50 items with one Scan to list the attributes seen. Billed like any read; not the whole table.";

    private const string QueryOnlyHint = " It needs dynamodb:Scan: a policy that grants Query only is refused.";

    private readonly Func<Task>? _reload;
    private readonly Func<Task>? _sample;

    /// <param name="error">The stage message of the describe that failed, shown while there is no description.</param>
    /// <param name="reload">The tab's refresh; null in a structure that cannot reload (nothing happens).</param>
    /// <param name="sample">The attribute sample the user asked for earlier, if any.</param>
    /// <param name="sampleError">Why the last sample failed; the previous sample stays shown.</param>
    /// <param name="takeSample">The tab's one-Scan read; null when this structure cannot sample.</param>
    public DocumentStructureViewModel(TableDescription? description, string? error, Func<Task>? reload = null,
        AttributeSample? sample = null, string? sampleError = null, Func<Task>? takeSample = null)
    {
        _reload = reload;
        _sample = takeSample;
        Error = error;
        Sample = sample;
        SampleError = sampleError;
        Sections = description is null ? [] : Build(description, sample);
    }

    /// <summary>The attributes seen by the last explicit sample; null until the user asks.</summary>
    public AttributeSample? Sample { get; }

    public string? SampleError { get; }

    public bool HasSampleError => SampleError is not null;

    /// <summary>The button's tooltip; the permission hint is added only once a sample failed.</summary>
    public string SampleTooltipNow => SampleError is null ? SampleTooltip : SampleTooltip + QueryOnlyHint;

    [RelayCommand]
    private Task TakeSample() => _sample?.Invoke() ?? Task.CompletedTask;

    /// <summary>Nothing described yet: true until the tab's first describe lands.</summary>
    public bool Empty => Sections.Count == 0;

    public string? Error { get; }

    public bool HasError => Error is not null;

    /// <summary>No description and no error: the tab has not described the table yet.</summary>
    public bool ShowNotDescribed => Empty && Error is null;

    public IReadOnlyList<DocumentStructureSection> Sections { get; }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task Reload() => _reload?.Invoke() ?? Task.CompletedTask;

    private static IReadOnlyList<DocumentStructureSection> Build(TableDescription d, AttributeSample? sample)
    {
        List<DocumentStructureSection> sections = [.. Build(d)];
        if (sample is not null) sections.Add(SampleSection(sample));
        return sections;
    }

    private static DocumentStructureSection SampleSection(AttributeSample sample)
    {
        var title = $"Attributes seen in the first {sample.ItemCount} items read";
        if (sample.ItemCount == 0) return new(title, [new("", EmptySampleText)]);
        List<DocumentStructureRow> rows = [];
        foreach (var a in sample.Attributes)
            rows.Add(new(a.Name, $"{string.Join(", ", a.Types)} · {a.Percent}%{(a.IsKey ? " · key" : "")}"));
        if (sample.Truncated) rows.Add(new("", $"Only the first {DocumentAttributeSample.MaxAttributes} attribute names are listed.", Dim: true));
        rows.Add(new("", SampleFootnote, Dim: true));
        return new(title, rows);
    }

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
        new("Stream and TTL", StreamAndTtl(d)),
    ];

    private const string ExpiryNote = "Expired items can stay visible for up to 48 hours before DynamoDB deletes them.";

    private static List<DocumentStructureRow> StreamAndTtl(TableDescription d)
    {
        List<DocumentStructureRow> rows = [new("Stream", StreamText(d))];
        if (d.StreamEnabled)
        {
            if (!string.IsNullOrEmpty(d.StreamArn)) rows.Add(new("Stream ARN", d.StreamArn, CopyText: d.StreamArn));
            if (!string.IsNullOrEmpty(d.StreamLabel)) rows.Add(new("Label", d.StreamLabel));
            rows.Add(new("", "dbExplorer does not read stream records.", Dim: true));
        }
        rows.Add(new("TTL", TtlText(d)));
        if (d.Ttl == TtlStatus.Enabled) rows.Add(new("", ExpiryNote, Dim: true));
        return rows;
    }

    private static string StreamText(TableDescription d)
    {
        if (!d.StreamEnabled && d.StreamView is null) return "Off";
        var meaning = d.StreamView switch
        {
            "KEYS_ONLY" => "only the key attributes",
            "NEW_IMAGE" => "the item after the change",
            "OLD_IMAGE" => "the item before the change",
            "NEW_AND_OLD_IMAGES" => "both images",
            _ => null,
        };
        return meaning is null ? $"On: {d.StreamView}" : $"On: {d.StreamView} · {meaning}";
    }

    /// <summary>Off only when AWS said so: a TTL that could not be read is never shown as off.</summary>
    private static string TtlText(TableDescription d) => d.Ttl switch
    {
        TtlStatus.Enabled => $"On: {d.TtlAttribute} (epoch seconds)",
        TtlStatus.Enabling => $"Turning on: {d.TtlAttribute}",
        TtlStatus.Disabling => "Turning off",
        TtlStatus.Disabled => "Off",
        _ => d.TtlDenied ? "unknown (dynamodb:DescribeTimeToLive is not allowed)" : "unknown (not read)",
    };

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
