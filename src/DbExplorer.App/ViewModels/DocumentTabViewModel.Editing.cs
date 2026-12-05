using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Documents;
using DbExplorer.Core.Model;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

public enum DocumentSaveStatus
{
    /// <summary>The write landed; the tab shows it.</summary>
    Done,

    /// <summary>The stored item differs from what the edit started from; <see cref="DocumentSaveResult.CurrentItem"/> is it.</summary>
    Conflict,

    /// <summary>The item no longer exists; nothing was saved.</summary>
    Missing,

    /// <summary>The server or the network refused; the row is untouched.</summary>
    Failed,

    /// <summary>The call was cut short: the write may or may not have landed.</summary>
    Unknown,

    /// <summary>Not sent: editing is off for this reason (read-only, not loaded, ...).</summary>
    Refused,

    /// <summary>The user said no to the production dialog or the delete confirmation.</summary>
    Declined,

    /// <summary>Another write of this tab is running: this one is ignored.</summary>
    Busy,
}

/// <summary>What an editor or a delete needs to show after a write attempt.</summary>
public sealed record DocumentSaveResult(DocumentSaveStatus Status, string Message = "", DocumentItem? CurrentItem = null)
{
    public bool IsDone => Status == DocumentSaveStatus.Done;
}

// Item editing: the reasons it is off, and the save, create and delete flows. The editor dialog (T10) and the grid wiring (T11)
// call these; nothing here writes without one of those calls, and every write goes through DocumentWriter and the write gate.
public sealed partial class DocumentTabViewModel
{
    public const string ReadFirstText = "Read the table first.";
    public const string IndexReadText = "Items read through an index may be incomplete: open the table itself to edit.";
    public const string SelectOneText = "Select one item.";
    public const string DeleteOneText = "Delete one item at a time.";
    public const string EditingOffText = "Editing items is not available for this connection.";
    public const string DescribingText = "Describing the table…";
    public const string SavedText = "Saved the item.";
    public const string CreatedText = "Created the item.";
    public const string DeletedText = "Deleted the item.";
    public const string CreatedHintText = "Created. Press F5 to read the table again.";
    public const string ConflictText = "This item changed since you read it. Only the attributes you changed were checked.";
    public const string MissingText = "This item no longer exists. Nothing was saved.";
    public const string GoneText = "This item no longer exists.";
    public const string UnknownOutcomeText = "The result is unknown: the write may have been applied. Reload the item to check.";

    private readonly ProductionApproval _productionApproval = new();
    private CancellationTokenSource? _writeCts;
    private bool _writing;

    private bool EditingAvailable =>
        (_hooks.ItemEditing ?? (kind => EngineCapabilities.For(kind).HasItemEditing))(Connection.Kind);

    /// <summary>The session when open: its config is the live one (a read-only flag flipped after the tab opened shows there).</summary>
    private DocumentSession? LiveSession => _hooks.FindSession?.Invoke(Connection.Id) is { IsClosed: false } s ? s : null;

    /// <summary>The reasons shared by every write, first match wins; null when the tab can write.</summary>
    private string? WriteDisabledReason()
    {
        if (!EditingAvailable) return EditingOffText;
        var session = LiveSession;
        if (session is not null ? session.Config.ReadOnly : Connection.ReadOnly) return DocumentWriteGate.ReadOnlyText;
        if (session is null || _applied is null || NotLoaded) return ReadFirstText;
        if (!string.IsNullOrWhiteSpace(_applied.Request.Index)) return IndexReadText;
        return null;
    }

    /// <summary>Why Edit is off for this grid row (null: it can run).</summary>
    public string? EditDisabledReasonFor(int row) =>
        WriteDisabledReason()
        ?? (row < 0 || row >= Items.Count ? SelectOneText : null)
        ?? (Description is null ? DescribingText : null);

    /// <summary>Why Delete is off for these grid rows (null: it can run).</summary>
    public string? DeleteDisabledReasonFor(IReadOnlyList<int> rows) =>
        WriteDisabledReason()
        ?? (rows.Count == 0 || rows.Any(r => r < 0 || r >= Items.Count) ? SelectOneText : null)
        ?? (rows.Count > 1 ? DeleteOneText : null)
        ?? (Description is null ? DescribingText : null);

    /// <summary>Why New is off (Duplicate also needs a row: see <see cref="EditDisabledReasonFor"/>).</summary>
    public string? NewDisabledReason => WriteDisabledReason() ?? (Description is null ? DescribingText : null);

    /// <summary>Why Edit is off for the selected row (null: it can run); the toolbar and the palette read it.</summary>
    public string? EditItemTipReason => EditDisabledReasonFor(SelectedRowIndex);

    /// <summary>Why Delete is off for the selected row (null: it can run).</summary>
    public string? DeleteItemTipReason => DeleteDisabledReasonFor([SelectedRowIndex]);

    public bool CanEditItem => EditItemTipReason is null;
    public bool CanNewItem => NewDisabledReason is null;
    public bool CanDeleteItem => DeleteItemTipReason is null;
    public string EditItemTip => EditItemTipReason ?? "Edit item";
    public string NewItemTip => NewDisabledReason ?? "New item";
    public string DeleteItemTip => DeleteItemTipReason ?? "Delete item";

    /// <summary>Repaints the toolbar buttons when what decides their state changed (selection, description, loading).</summary>
    private void RaiseEditingState()
    {
        foreach (var name in (ReadOnlySpan<string>)[nameof(EditItemTipReason), nameof(DeleteItemTipReason), nameof(CanEditItem),
                     nameof(CanNewItem), nameof(CanDeleteItem), nameof(EditItemTip), nameof(NewItemTip), nameof(DeleteItemTip)])
            OnPropertyChanged(name);
    }

    string? IDocumentGridHost.NewDisabledReason => NewDisabledReason;

    Task IDocumentGridHost.NewItemAsync() => OpenEditorAsync(DocumentEditMode.Create, -1);

    string? IDocumentGridHost.EditDisabledReasonFor(int row) => EditDisabledReasonFor(row);

    string? IDocumentGridHost.DeleteDisabledReasonFor(IReadOnlyList<int> rows) => DeleteDisabledReasonFor(rows);

    Task IDocumentGridHost.EditRowAsync(int row) => EditItemAsync(row);

    Task IDocumentGridHost.DeleteRowsAsync(IReadOnlyList<int> rows) => rows.Count == 1 ? DeleteItemAsync(rows[0]) : Task.CompletedTask;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task EditItem() => EditItemAsync(SelectedRowIndex);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task NewItem() => OpenEditorAsync(DocumentEditMode.Create, -1);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task DuplicateItem() => OpenEditorAsync(DocumentEditMode.Duplicate, SelectedRowIndex);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task DeleteItem() => DeleteItemAsync(SelectedRowIndex);

    /// <summary>Opens the editor on this grid row. When editing is off the reason goes to the status line and nothing opens.</summary>
    public Task EditItemAsync(int row) => OpenEditorAsync(DocumentEditMode.Edit, row);

    private async Task OpenEditorAsync(DocumentEditMode mode, int row)
    {
        var reason = mode == DocumentEditMode.Create ? NewDisabledReason : EditDisabledReasonFor(row);
        if (reason is null && (_hooks.EditDialogs is null || Description is null)) reason = ReadFirstText;
        if (reason is not null)
        {
            StatusText = reason;
            return;
        }
        var description = Description!;
        var source = mode == DocumentEditMode.Create ? null : Items[row];
        var editor = new DocumentItemEditorViewModel(
            mode, description, source,
            mode == DocumentEditMode.Create ? DocumentItemEditorViewModel.BlankText(description) : null,
            plan => SaveEditAsync(plan, row),
            () => _hooks.Dialogs.ConfirmAsync(new ConfirmRequest("Discard changes", "Discard your changes?", "Discard")));
        try
        {
            await _hooks.EditDialogs!.EditDocumentItemAsync(editor);
        }
        finally
        {
            editor.Dispose();
        }
    }

    /// <summary>Saves an edit or a create planned by <see cref="DocumentEditPlanner"/>. Never throws.</summary>
    /// <param name="row">The grid row being edited; ignored for a create.</param>
    public async Task<DocumentSaveResult> SaveEditAsync(EditPlan plan, int row)
    {
        var create = plan.Kind == EditPlanKind.Create;
        if (!create && plan.Kind != EditPlanKind.Update)
            return new DocumentSaveResult(DocumentSaveStatus.Refused, plan.Errors.FirstOrDefault()?.Message ?? "Nothing to save.");
        if (_writing) return new DocumentSaveResult(DocumentSaveStatus.Busy);
        var reason = create ? NewDisabledReason : EditDisabledReasonFor(row);
        if (reason is not null) return new DocumentSaveResult(DocumentSaveStatus.Refused, reason);
        if (_hooks.WriteGate is not { } gate || LiveSession is not { } session || Description is not { } description)
            return new DocumentSaveResult(DocumentSaveStatus.Refused, ReadFirstText);

        _writing = true;
        try
        {
            var keyText = DocumentEditPlanner.PlanDelete(description, create ? plan.Put!.Item : Items[row]).KeyText;
            var decision = await gate.AskAsync(session.Config, create ? WriteKind.Create : WriteKind.Update, Table, [keyText], _productionApproval);
            if (decision != WriteDecision.Allowed) return Refusal(decision);

            var writer = new DocumentWriter(session);
            var result = await RunWriteAsync(ct => create
                ? writer.PutAsync(plan.Put!, ct)
                : writer.UpdateAsync(plan.Update!, ct));
            if (result.Early is { } early) return early;
            var written = result.Written!;

            if (written.Outcome == WriteOutcome.ConditionFailed)
            {
                return written.Item is { } current
                    ? new DocumentSaveResult(DocumentSaveStatus.Conflict, ConflictText, current)
                    : new DocumentSaveResult(DocumentSaveStatus.Missing, MissingText);
            }

            if (create)
            {
                AppendItem(plan.Put!.Item);
                PageHint = CreatedHintText;
                StatusText = WithCapacity(CreatedText, written.ConsumedCapacity);
            }
            else
            {
                if (written.Item is { } fresh) ReplaceItem(row, fresh);
                StatusText = WithCapacity(SavedText, written.ConsumedCapacity);
            }
            return new DocumentSaveResult(DocumentSaveStatus.Done, StatusText, written.Item);
        }
        finally
        {
            _writing = false;
        }
    }

    /// <summary>Deletes the item on this grid row after a confirmation (the production dialog replaces it). Never throws.</summary>
    public async Task<DocumentSaveResult> DeleteItemAsync(int row)
    {
        if (_writing) return new DocumentSaveResult(DocumentSaveStatus.Busy);
        var reason = DeleteDisabledReasonFor([row]);
        if (reason is not null) return new DocumentSaveResult(DocumentSaveStatus.Refused, reason);
        if (_hooks.WriteGate is not { } gate || LiveSession is not { } session || Description is not { } description)
            return new DocumentSaveResult(DocumentSaveStatus.Refused, ReadFirstText);
        var plan = DocumentEditPlanner.PlanDelete(description, Items[row]);
        if (plan.Request is not { } request)
            return new DocumentSaveResult(DocumentSaveStatus.Refused, plan.Errors.FirstOrDefault()?.Message ?? "Nothing to delete.");

        _writing = true;
        try
        {
            if (!gate.IsProduction(session.Config))
            {
                var confirmed = await _hooks.Dialogs.ConfirmAsync(new ConfirmRequest(
                    "Delete item", $"Delete the item {plan.KeyText} from \"{Table}\"? This cannot be undone.", "Delete", Tone: DialogTone.Danger));
                if (!confirmed) return new DocumentSaveResult(DocumentSaveStatus.Declined);
            }
            var decision = await gate.AskAsync(session.Config, WriteKind.Delete, Table, [plan.KeyText], null);
            if (decision != WriteDecision.Allowed) return Refusal(decision);

            var writer = new DocumentWriter(session);
            var result = await RunWriteAsync(ct => writer.DeleteAsync(request, ct));
            if (result.Early is { } early) return early;
            var written = result.Written!;

            RemoveItem(row);
            if (written.Outcome == WriteOutcome.ConditionFailed)
            {
                StatusText = GoneText;
                return new DocumentSaveResult(DocumentSaveStatus.Missing, GoneText);
            }
            StatusText = WithCapacity($"{DeletedText} · {Count(Items.Count, "item")} shown", written.ConsumedCapacity);
            return new DocumentSaveResult(DocumentSaveStatus.Done, StatusText);
        }
        finally
        {
            _writing = false;
        }
    }

    private static DocumentSaveResult Refusal(WriteDecision decision) => decision == WriteDecision.RefusedReadOnly
        ? new DocumentSaveResult(DocumentSaveStatus.Refused, DocumentWriteGate.ReadOnlyText)
        : new DocumentSaveResult(DocumentSaveStatus.Declined);

    private readonly record struct WriteRun(DocumentWriteResult? Written, DocumentSaveResult? Early);

    /// <summary>
    /// Runs one write off the UI thread under the tab's lifetime token. A cancellation during the call is "unknown": the
    /// request may have landed.
    /// </summary>
    private async Task<WriteRun> RunWriteAsync(Func<CancellationToken, Task<DocumentWriteResult>> write)
    {
        var cts = _writeCts = new CancellationTokenSource();
        try
        {
            return new WriteRun(await Task.Run(() => write(cts.Token), CancellationToken.None), null);
        }
        catch (OperationCanceledException)
        {
            return new WriteRun(null, new DocumentSaveResult(DocumentSaveStatus.Unknown, UnknownOutcomeText));
        }
        catch (ObjectDisposedException)
        {
            return new WriteRun(null, new DocumentSaveResult(DocumentSaveStatus.Failed, ConnectionClosedText));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new WriteRun(null, new DocumentSaveResult(DocumentSaveStatus.Failed, ErrorText.Describe(e)));
        }
        finally
        {
            if (ReferenceEquals(_writeCts, cts)) _writeCts = null;
            cts.Dispose();
        }
    }

    private static string WithCapacity(string text, double? wcu) =>
        wcu is { } w ? $"{text} · {w.ToString("0.###", CultureInfo.InvariantCulture)} WCU" : text;

    // ---- the page after a write: no re-read, the rows on screen are patched ----

    private void ReplaceItem(int row, DocumentItem item)
    {
        var items = Items.ToList();
        items[row] = item;
        ShowPatched(items, selected: row);
    }

    private void AppendItem(DocumentItem item)
    {
        var items = Items.ToList();
        items.Add(item);
        if (_pageCounts.Count > 0) _pageCounts[^1]++;
        ShowPatched(items, selected: items.Count - 1);
    }

    private void RemoveItem(int row)
    {
        var items = Items.ToList();
        items.RemoveAt(row);
        if (_pageCounts.Count > 0) _pageCounts[^1] = Math.Max(0, _pageCounts[^1] - 1);
        ShowPatched(items, selected: -1);
        if (items.Count == 0 && !CanNext) PageHint = NoItemsText;
    }

    private void ShowPatched(List<DocumentItem> items, int selected)
    {
        _columns.Add(items);
        var names = _columns.Names;
        if (GridColumns.Count != names.Count) GridColumns = BuildColumns(names);
        Items = items;
        Rows = BuildRows(items, names);
        if (_applied?.Mode == DocumentMode.Query) TotalText = $"{Count(_pageCounts.Sum(), "item")} so far";
        SelectedRowIndex = selected;
    }
}
