using System.Globalization;
using DbExplorer.App.Settings;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Export;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

public sealed partial class DocumentTabViewModel : IGridExportHost
{
    public const string OnlyLoadedText = "Only the loaded items can be exported.";
    public const string AllPagesNote = "Reading every page of this read is billed like a Scan.";
    public const string ReadFinishedText = "Load the pages you need, or use All to read the rest.";

    private double _exportCapacity;
    private bool _exportCapacityKnown;

    /// <summary>Copy and export of the grid; set by the shell.</summary>
    public ExportServices? ExportServices { get; set; }

    /// <summary>Built from <see cref="Items"/>, never from the cell text: nested values and types survive.</summary>
    public ExportContext CreateExportContext(IReadOnlyList<ResultColumn> columns, IReadOnlyList<object?[]> rows, GridSlice? selection)
    {
        var names = columns.Select(c => c.Name).ToList();
        var items = Items;
        var index = _applied?.Request.Index;
        var allPages = CanExportAllPages;
        return new ExportContext
        {
            Columns = DocumentExport.Columns(names),
            Rows = items.Select(i => DocumentExport.CsvRow(i, names)).ToList(),
            JsonItems = items,
            IsDocument = true,
            Selection = selection,
            Kind = DbKind.DynamoDb,
            Table = null,
            KeyColumns = (Description?.Keys ?? []).Select(k => k.Name).ToList(),
            BaseName = string.IsNullOrWhiteSpace(index) ? Table : $"{Table}-{index}",
            OpenAllRowsFor = allPages ? (kind, ct) => OpenAllPagesAsync(kind, names, ct) : null,
            ConfirmAll = allPages ? ConfirmAllPagesAsync : null,
            AllRowsReport = allPages ? CapacityReport : null,
            AllRowsNote = allPages ? AllPagesNote : null,
            AllRowsUnavailable = allPages ? null : _applied is null ? OnlyLoadedText : ReadFinishedText,
        };
    }

    // One page: everything is already loaded, All would only read it again.
    private bool CanExportAllPages => _applied is not null && (CanNext || PageNumber > 1);

    /// <summary>The same cost question as a Scan, asked before the first page is requested.</summary>
    private async Task<bool> ConfirmAllPagesAsync(CancellationToken ct)
    {
        var applied = _applied;
        if (applied is null) return false;
        var index = ReadIndex(applied.Request.Index);
        var size = index?.SizeBytes ?? Description?.SizeBytes;
        if (!ScanGuard.NeedsConfirmation(applied.Mode, size, SettingsService.Instance.Current.Data.ScanConfirmMegabytes)) return true;
        return await _hooks.Dialogs.ConfirmAsync(new ConfirmRequest(
            "Scan table", ScanGuard.ConfirmMessage(Table, size!.Value, applied.Request.Index), "Scan", Tone: DialogTone.Danger));
    }

    private async Task<RowSource> OpenAllPagesAsync(ExportKind kind, IReadOnlyList<string> names, CancellationToken ct)
    {
        var applied = _applied ?? throw new InvalidOperationException(OnlyLoadedText);
        var session = await _hooks.ResolveSessionAsync(Config, ct);
        _exportCapacity = 0;
        _exportCapacityKnown = false;
        var inner = DocumentExport.AllPages(session.Client, applied.Request, names, kind == ExportKind.DocumentJson, page =>
        {
            if (page.ConsumedCapacity is not { } rcu) return;
            _exportCapacity += rcu;
            _exportCapacityKnown = true;
        });
        // The client may work synchronously before its first await: keep it off the UI thread.
        return (sink, token) => Task.Run(() => inner(sink, token), token);
    }

    private string? CapacityReport() =>
        _exportCapacityKnown ? $"Consumed {_exportCapacity.ToString("0.###", CultureInfo.InvariantCulture)} RCU." : null;
}
