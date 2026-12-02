using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.Views;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.ViewModels;

/// <summary>A section of the shortcut list after filtering.</summary>
public sealed record ShortcutGroupViewModel(string Title, IReadOnlyList<ShortcutRowViewModel> Rows);

/// <summary>
/// Every command of <see cref="ShortcutCatalogue"/> with its keys, editable: a rebindable row takes keys from
/// <see cref="AssignAsync"/>, loses them through <see cref="RemoveGesture"/> and goes back to the defaults with
/// <see cref="ResetRow"/>; a fixed row is listed greyed. All edits go through <see cref="KeyBindingService"/>, which applies and
/// persists them, and the rows follow its <c>Changed</c> event, so a change made elsewhere shows here too. The search box filters
/// by title, description and key; the whole list copies as a markdown table.
/// </summary>
public sealed partial class ShortcutsSettingsPage : SettingsPageViewModel, IDisposable
{
    private readonly SettingsContext _ctx;
    private readonly KeyBindingService _keys;
    private readonly List<(string Title, List<ShortcutRowViewModel> Rows)> _sections = [];
    private readonly Dictionary<string, ShortcutRowViewModel> _rowsById = new(StringComparer.Ordinal);
    private string _dialogQuery = "";

    public ShortcutsSettingsPage(SettingsContext ctx)
        : base("shortcuts", "Shortcuts", "IconKeyboard", "Click a key box and press the keys to change a shortcut. Fixed shortcuts cannot be changed.")
    {
        _ctx = ctx;
        // A context built without the application's service (tests, tools) reads the bindings of its own settings.
        _keys = ctx.Keys ?? new KeyBindingService(ctx.Service);

        var bySection = new Dictionary<string, List<ShortcutRowViewModel>>(StringComparer.Ordinal);
        foreach (var command in ShortcutCatalogue.All)
        {
            var row = new ShortcutRowViewModel(this, command);
            _rowsById[command.Id] = row;
            if (!bySection.TryGetValue(command.Section, out var rows)) bySection[command.Section] = rows = [];
            rows.Add(row);
        }
        // The card's order for the sections it knows, then the others (Menus) as the catalogue lists them.
        var titles = ShortcutCatalog.SectionOrder.Where(bySection.ContainsKey).Concat(bySection.Keys.Except(ShortcutCatalog.SectionOrder));
        foreach (var title in titles) _sections.Add((title, bySection[title]));

        RefreshRows();
        Rebuild();
        _keys.Changed += OnKeysChanged;
    }

    public override bool IsGeneric => false;

    /// <summary>True while some shortcut differs from its default.</summary>
    public override bool CanReset => _keys.Map.Overrides.Count > 0;

    /// <summary>The page's own search box (title, description or key).</summary>
    [ObservableProperty] private string _searchText = "";

    public IReadOnlyList<ShortcutGroupViewModel> VisibleSections { get; private set; } = [];

    public bool HasNoShortcuts => VisibleSections.Count == 0;

    /// <summary>The row of a command, or null for an unknown id; rows are the same instances for the life of the page.</summary>
    public ShortcutRowViewModel? Row(string commandId) => _rowsById.GetValueOrDefault(commandId);

    partial void OnSearchTextChanged(string value) => Rebuild();

    public override bool MatchesQuery(string query) =>
        string.IsNullOrWhiteSpace(query)
        || "shortcuts keyboard keys hotkeys".Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
        || Title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
        || _rowsById.Values.Any(r => r.Matches(query));

    public override void Filter(string query)
    {
        _dialogQuery = query ?? "";
        base.Filter(query ?? "");
        Rebuild();
    }

    // ---- edits ----

    /// <summary>
    /// Gives the command this gesture. False when nothing changed: the gesture is refused (the row's message says why), the user
    /// declined to take it from another command, or the command has it already. An AltGr-prone gesture is applied with a warning.
    /// </summary>
    public async Task<bool> AssignAsync(string commandId, Gesture gesture)
    {
        if (Row(commandId) is not { } row) throw new ArgumentException($"No shortcut command '{commandId}'.", nameof(commandId));
        row.SetMessage(null, false);
        if (row.IsFixed)
        {
            row.SetMessage("This shortcut is fixed.", false);
            return false;
        }

        gesture = GestureKeys.Canonical(gesture);
        var check = GestureRules.Validate(gesture);
        if (!check.IsAllowed)
        {
            row.SetMessage(check.Message, false);
            return false;
        }

        // Same text means same chip: Ctrl+Cancel next to Ctrl+Pause would only show a second "Ctrl+Break".
        var label = GestureKeys.UsText(gesture);
        if (_keys.GesturesOf(commandId).Any(g => g == gesture || GestureKeys.UsText(g) == label)) return false;

        var conflicts = _keys.Map.Conflicts(commandId, gesture);
        bool saved;
        if (conflicts.Count == 0) saved = _keys.Add(commandId, gesture);
        else
        {
            if (conflicts.Where(c => c.Reserved).Select(c => c.With.Title).Distinct().ToList() is { Count: > 0 } reserved)
            {
                row.SetMessage($"Reserved by {string.Join(", ", reserved)}", false);
                return false;
            }

            var titles = string.Join(", ", conflicts.Select(c => c.With.Title).Distinct());
            var shown = KeyLabels.Show(label);
            if (_ctx.Confirm is null)
            {
                row.SetMessage($"{shown} is already used by {titles}.", false);
                return false;
            }
            if (!await _ctx.Confirm("Shortcut already used", $"{shown} is also used by {titles}. Use it here? {titles} will lose it.")) return false;
            saved = _keys.TakeOver(commandId, gesture);
        }

        // The change refreshed the rows (and cleared their messages): what is to be said about this one comes after.
        if (!saved) row.SetMessage("The change is applied but could not be saved to the settings file.", true);
        // A gesture the command shipped with is not the user's choice: no AltGr warning for it (a removed default put back).
        else if (check.Message is { } warning && !ShortcutCatalogue.Find(commandId)!.Defaults.Contains(gesture)) row.SetMessage(warning, true);
        return true;
    }

    /// <summary>Removes the gesture from a rebindable command (the row becomes unassigned when it was the last one).</summary>
    public void RemoveGesture(string commandId, Gesture gesture) => RemoveGestures(commandId, [gesture]);

    internal void RemoveGestures(string commandId, IEnumerable<Gesture> gestures)
    {
        if (Row(commandId) is not { IsFixed: false }) return;
        foreach (var gesture in gestures) _keys.Remove(commandId, gesture);
    }

    /// <summary>Back to the default keys of one command.</summary>
    public void ResetRow(string commandId)
    {
        if (Row(commandId) is { IsFixed: false }) _keys.Reset(commandId);
    }

    public override void ResetToDefaults() => _keys.ResetAll();

    // ---- presets ----

    /// <summary>The names the preset box offers (<see cref="ShortcutPresets.All"/>).</summary>
    public IReadOnlyList<string> PresetNames { get; } = [.. ShortcutPresets.All.Select(p => p.Name)];

    /// <summary>The box's choice. A preset is an action, not a mode: it is cleared once applied.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplySelectedPresetCommand))]
    [NotifyPropertyChangedFor(nameof(ApplyTooltip))]
    private string? _selectedPreset;

    /// <summary>What the Apply button says: what it does, or why it is disabled.</summary>
    public string ApplyTooltip => SelectedPreset is null ? "Choose a preset first" : "Replace all your shortcuts with a preset";

    private bool CanApplySelectedPreset() => SelectedPreset is not null;

    [RelayCommand(CanExecute = nameof(CanApplySelectedPreset))]
    private async Task ApplySelectedPreset()
    {
        if (SelectedPreset is { } name && await ApplyPresetAsync(name)) SelectedPreset = null;
    }

    /// <summary>
    /// Replaces every shortcut with the preset's after the user confirms: the question counts the custom shortcuts that go and names
    /// the commands left without a key. Both come from the preset applied to a copy of the map, so nothing changes before the yes.
    /// </summary>
    public Task<bool> ApplyPresetAsync(string name) =>
        ApplyPresetAsync(ShortcutPresets.All.FirstOrDefault(p => p.Name == name) ?? throw new ArgumentException($"No shortcut preset '{name}'.", nameof(name)));

    // Internal for the tests, which apply a hand-made preset (the public overload only knows the shipped ones).
    internal async Task<bool> ApplyPresetAsync(ShortcutPreset preset)
    {
        // Without a way to ask, applying would replace every custom shortcut unannounced: that is worse than doing nothing.
        if (_ctx.Confirm is null) return false;

        var now = _keys.Map;
        var after = now.ApplyPreset(preset);
        // Commands that have a key now and none after: a command that never had one is not a loss.
        var losing = ShortcutCatalogue.All
            .Where(c => c.Rebindable && now.GesturesOf(c.Id).Count > 0 && after.GesturesOf(c.Id).Count == 0)
            .Select(c => c.Title).ToList();
        var replaced = now.Overrides.Count;

        var lost = losing.Count > 0 ? $"These commands will have no shortcut: {string.Join(", ", losing)}." : null;
        var question = replaced > 0
            ? $"{preset.Name} replaces your {replaced} custom shortcut{(replaced == 1 ? "" : "s")}." + (lost is null ? "" : " " + lost)
            : $"Apply {preset.Name}?" + (lost is null ? "" : " " + lost);
        if (!await _ctx.Confirm("Apply preset", question)) return false;

        _keys.ApplyPreset(preset);
        return true;
    }

    /// <summary>Puts one row in capture (the view then waits for a key press); only one row captures at a time.</summary>
    internal void BeginCapture(ShortcutRowViewModel row)
    {
        foreach (var other in _rowsById.Values) other.IsCapturing = ReferenceEquals(other, row);
    }

    // ---- rows ----

    private void OnKeysChanged()
    {
        RefreshRows();
        Rebuild();
        OnPropertyChanged(nameof(CanReset));
    }

    private void RefreshRows()
    {
        var map = _keys.Map;
        foreach (var row in _rowsById.Values) row.Refresh(map);
    }

    private void Rebuild()
    {
        IEnumerable<ShortcutRowViewModel> Keep(string sectionTitle, List<ShortcutRowViewModel> rows)
        {
            // A query naming the section ("table") keeps its shortcuts; otherwise each row is matched on its own.
            var kept = rows.AsEnumerable();
            foreach (var query in new[] { SearchText, PageNamed(_dialogQuery) ? "" : _dialogQuery })
                if (!string.IsNullOrWhiteSpace(query) && !sectionTitle.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
                    kept = kept.Where(r => r.Matches(query));
            return kept;
        }

        var next = _sections
            .Select(s => new ShortcutGroupViewModel(s.Title, Keep(s.Title, s.Rows).ToList()))
            .Where(g => g.Rows.Count > 0)
            .ToList();
        // A key change mostly leaves the same rows visible: keeping the list keeps the view (and its focus and scroll) as it is.
        if (next.Count == VisibleSections.Count
            && next.Zip(VisibleSections).All(p => p.First.Title == p.Second.Title && p.First.Rows.SequenceEqual(p.Second.Rows)))
            return;
        VisibleSections = next;
        OnPropertyChanged(nameof(VisibleSections));
        OnPropertyChanged(nameof(HasNoShortcuts));
    }

    private bool PageNamed(string query) =>
        string.IsNullOrWhiteSpace(query) || Title.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase)
        || "shortcuts keyboard keys hotkeys".Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The full list as markdown (one table per section) with the keys in force, whatever the search shows.</summary>
    public string ToMarkdown()
    {
        var sb = new StringBuilder("# dbExplorer keyboard shortcuts\n");
        foreach (var (title, rows) in _sections)
        {
            sb.Append("\n## ").Append(title).Append("\n\n| Shortcut | Action |\n| --- | --- |\n");
            foreach (var row in rows)
            {
                var keys = row.Gestures.Count == 0 ? row.KeysText : $"`{row.KeysText}`";
                sb.Append("| ").Append(keys).Append(" | ").Append(row.Description.Replace("|", "\\|")).Append(" |\n");
            }
        }
        return sb.ToString();
    }

    [RelayCommand]
    private async Task CopyMarkdownAsync()
    {
        if (_ctx.CopyText is { } copy) await copy(ToMarkdown());
    }

    /// <summary>Stops following the key bindings; the dialog calls it when it closes.</summary>
    public void Dispose() => _keys.Changed -= OnKeysChanged;
}
