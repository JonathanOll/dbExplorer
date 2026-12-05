using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Documents;

namespace DbExplorer.App.ViewModels;

public enum DocumentEditMode { Edit, Create, Duplicate }

/// <summary>What the editor dialog returns: whether the item was written.</summary>
public sealed record DocumentItemEditResult(bool Saved);

/// <summary>One line of the error list; <paramref name="Line"/> is 0 for an error that has no place in the text.</summary>
public sealed record DocumentEditorError(string Message, int Line, int Column)
{
    public string Display => Line > 0 ? $"Line {Line}, column {Column}: {Message}" : Message;
}

/// <summary>
/// State of the item editor dialog: the typed JSON text, its errors (parse errors with their place, then the planner's), the
/// plan Save would send and the outcome of a save. No window and no network here: Save calls the tab's delegate.
/// </summary>
public sealed partial class DocumentItemEditorViewModel : ObservableObject, IDisposable
{
    public const string NoChangeText = "No change.";
    public const string SavingText = "Saving…";
    public const string DuplicateKeyText = "An item with this key already exists. Change the key and save again.";
    public const string LoadCurrentText = "Load the current item";
    private static readonly TimeSpan DefaultDebounce = TimeSpan.FromMilliseconds(250);

    private readonly TableDescription _table;
    private readonly Func<EditPlan, Task<DocumentSaveResult>> _save;
    private readonly Func<Task<bool>>? _confirmDiscard;
    private readonly TimeSpan _debounce;
    private readonly Debouncer _timer = new();
    private DocumentItem? _original;
    private DocumentItem? _current;
    private string _baseline;

    /// <param name="original">The item an Edit starts from (the plan compares with it); the text of a duplicate comes from it too.</param>
    /// <param name="initialText">The text to start with; null writes <paramref name="original"/>.</param>
    /// <param name="debounce">Delay between typing and the check; zero checks at once (tests).</param>
    public DocumentItemEditorViewModel(
        DocumentEditMode mode, TableDescription table, DocumentItem? original, string? initialText,
        Func<EditPlan, Task<DocumentSaveResult>> save, Func<Task<bool>>? confirmDiscard = null, TimeSpan? debounce = null)
    {
        Mode = mode;
        _table = table;
        _original = mode == DocumentEditMode.Edit ? original : null;
        _save = save;
        _confirmDiscard = confirmDiscard;
        _debounce = debounce ?? DefaultDebounce;
        _text = initialText ?? (original is null ? BlankText(table) : DocumentTypedJson.Write(original));
        _baseline = _text;
        TableName = table.Name;
        KeyText = mode == DocumentEditMode.Edit && original is not null
            ? DocumentEditPlanner.PlanDelete(table, original).KeyText
            : "Key: " + string.Join(", ", table.Keys.Select(k => $"{k.Name} ({k.Type})"));
        Title = mode switch { DocumentEditMode.Edit => "Edit item", DocumentEditMode.Create => "New item", _ => "Duplicate item" };
        SaveText = mode == DocumentEditMode.Edit ? "Save" : "Create";
        Validate();
    }

    public DocumentEditMode Mode { get; }

    public string TableName { get; }

    public string KeyText { get; }

    public string Title { get; }

    public string SaveText { get; }

    public ObservableCollection<DocumentEditorError> Errors { get; } = [];

    /// <summary>The text a create starts with: only the key attributes, as <c>{ "pk": { "S": "" } }</c>.</summary>
    public static string BlankText(TableDescription table)
    {
        var attributes = table.Keys.Select(k => new KeyValuePair<string, DocumentValue>(k.Name, k.Type switch
        {
            "N" => new DocNumber("0"),
            "B" => new DocBinary([]),
            _ => new DocString(""),
        })).ToList();
        return DocumentTypedJson.Write(new DocumentItem(attributes));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDirty))]
    private string _text;

    [ObservableProperty]
    private EditPlan? _plan;

    [ObservableProperty]
    private string _changeSummary = "";

    [ObservableProperty]
    private string _sizeText = "";

    [ObservableProperty]
    private string? _overLimitWarning;

    [ObservableProperty]
    private string? _banner;

    [ObservableProperty]
    private bool _bannerIsError;

    [ObservableProperty]
    private bool _canLoadCurrent;

    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Set once the dialog should close; the view closes with <see cref="DocumentItemEditResult"/>.</summary>
    [ObservableProperty]
    private bool _isClosed;

    public bool Saved { get; private set; }

    public bool IsDirty => !string.Equals(Text, _baseline, StringComparison.Ordinal);

    public bool HasErrors => Errors.Count > 0;

    public bool HasBanner => Banner is not null;

    public bool CanSave => !IsBusy && Errors.Count == 0 && Plan is { Kind: EditPlanKind.Update or EditPlanKind.Create };

    /// <summary>Tooltip of Save: what it does, or why it is off (the first error, or "No change.").</summary>
    public string SaveTip => IsBusy ? SavingText
        : Errors.Count > 0 ? Errors[0].Display
        : Plan is null or { Kind: EditPlanKind.NoChange } ? NoChangeText
        : $"{SaveText} the item (Ctrl+Enter)";

    partial void OnTextChanged(string value)
    {
        if (_debounce <= TimeSpan.Zero) Validate();
        else _timer.Schedule(_debounce, () => Dispatcher.UIThread.Post(Validate));
    }

    partial void OnBannerChanged(string? value) => OnPropertyChanged(nameof(HasBanner));

    partial void OnIsBusyChanged(bool value) => Refresh();

    /// <summary>Parses and plans the current text now (the typing delay is skipped).</summary>
    public void Validate()
    {
        _timer.Cancel();
        Errors.Clear();
        EditPlan? plan = null;
        var parsed = DocumentTypedJson.Parse(Text);
        foreach (var e in parsed.Errors) Errors.Add(new DocumentEditorError(e.Message, e.Line, e.Column));
        if (parsed.Item is { } item)
        {
            plan = Mode == DocumentEditMode.Edit && _original is not null
                ? DocumentEditPlanner.PlanEdit(_table, _original, item)
                : DocumentEditPlanner.PlanCreate(_table, item);
            foreach (var e in plan.Errors) Errors.Add(new DocumentEditorError(e.Message, 0, 0));
        }
        Plan = plan;
        ChangeSummary = Summarize(plan, parsed.Item);
        SizeText = plan is null ? "" : FormatSize(plan.ApproxBytes);
        OverLimitWarning = plan?.Warnings.FirstOrDefault();
        Refresh();
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(HasErrors));
        OnPropertyChanged(nameof(CanSave));
        OnPropertyChanged(nameof(SaveTip));
        SaveCommand.NotifyCanExecuteChanged();
    }

    private static string Summarize(EditPlan? plan, DocumentItem? item)
    {
        if (plan is null) return "";
        if (plan.Kind == EditPlanKind.NoChange) return NoChangeText;
        if (plan.Kind == EditPlanKind.Create)
        {
            var n = item?.Attributes.Count ?? 0;
            return $"New item with {n.ToString(CultureInfo.InvariantCulture)} attribute{(n == 1 ? "" : "s")}.";
        }
        if (plan.Kind != EditPlanKind.Update) return "";
        var parts = new List<string>();
        if (plan.Set.Count > 0) parts.Add($"Set {Join(plan.Set)}");
        if (plan.Removed.Count > 0) parts.Add($"{(parts.Count == 0 ? "Remove" : "remove")} {Join(plan.Removed)}");
        return string.Join(", ", parts) + ".";
    }

    private static string Join(IReadOnlyList<string> names) =>
        names.Count <= 4 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more";

    private static string FormatSize(long bytes) => bytes < 1024
        ? $"About {bytes.ToString(CultureInfo.InvariantCulture)} B of 400 KB"
        : $"About {(bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} KB of 400 KB";

    [RelayCommand(CanExecute = nameof(CanSave), AllowConcurrentExecutions = false)]
    private async Task SaveAsync()
    {
        Validate();   // the text may have changed since the last delayed check
        if (!CanSave || Plan is not { } plan) return;
        Banner = null;
        CanLoadCurrent = false;
        IsBusy = true;
        try
        {
            Apply(await _save(plan));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            ShowBanner(e.Message, error: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Apply(DocumentSaveResult result)
    {
        switch (result.Status)
        {
            case DocumentSaveStatus.Done:
                Saved = true;
                IsClosed = true;
                break;
            case DocumentSaveStatus.Conflict when Mode == DocumentEditMode.Edit:
                _current = result.CurrentItem;
                CanLoadCurrent = _current is not null;
                ShowBanner(result.Message, error: false);
                break;
            case DocumentSaveStatus.Conflict:
                ShowBanner(DuplicateKeyText, error: true);
                break;
            case DocumentSaveStatus.Missing:
            case DocumentSaveStatus.Unknown:
                ShowBanner(result.Message, error: false);
                break;
            case DocumentSaveStatus.Failed:
            case DocumentSaveStatus.Refused:
                ShowBanner(result.Message, error: true);
                break;
            // Declined: the user said no to a confirmation, nothing to explain. Busy: another write is running.
        }
    }

    private void ShowBanner(string text, bool error)
    {
        BannerIsError = error;
        Banner = text;
    }

    /// <summary>Replaces the text by the stored item and plans against it: the edit now starts from what the server holds.</summary>
    [RelayCommand]
    private void LoadCurrent()
    {
        if (_current is not { } current) return;
        _original = current;
        _current = null;
        Text = DocumentTypedJson.Write(current);
        _baseline = Text;
        CanLoadCurrent = false;
        Banner = null;
        OnPropertyChanged(nameof(IsDirty));
        Validate();
    }

    /// <summary>Closes without saving; asks first when the text was changed.</summary>
    [RelayCommand]
    private async Task CancelAsync()
    {
        if (IsBusy) return;
        if (IsDirty && _confirmDiscard is not null && !await _confirmDiscard()) return;
        IsClosed = true;
    }

    public void Dispose() => _timer.Dispose();
}
