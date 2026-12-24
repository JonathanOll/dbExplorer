using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>One action of an update, already checked and cleaned.</summary>
/// <param name="Id">The action of the tab it is; null for a new one.</param>
/// <param name="Description">Null keeps the one there is; empty removes it.</param>
/// <param name="Sql">Null keeps the one there is (never for a new action).</param>
/// <param name="Checks">Null keeps the rules there are; empty removes them.</param>
/// <param name="Section">Like <paramref name="Description"/>, as are the icon and the note.</param>
internal sealed record ProposedAction(
    Guid? Id, ConnectionConfig Connection, string Label, string? Description, string? Sql, ActionChecks? Checks,
    string? Section = null, string? Icon = null, string? Note = null);

/// <summary>What an update says of the tab itself: null keeps, an empty description or icon removes.</summary>
internal sealed record ProposedHeader(string? Title, string? Description, string? Icon);

/// <summary>What Claude changes in an open tab, and the one step back.</summary>
public sealed partial class ActionTabViewModel
{
    private const string NewMark = "New";
    private const string ChangedMark = "Changed by Claude";

    private sealed record Previous(string Title, string? Description, string? Icon, bool FromClaude,
        IReadOnlyList<(ActionCardViewModel Card, string? Mark)> Cards);

    private Previous? _previous;

    /// <summary>What the last update did, naming the removed steps; null when there is nothing to undo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUndoClaude))]
    private string? _claudeChangeSummary;

    public bool CanUndoClaude => _previous is not null;

    /// <summary>
    /// Makes the tab hold these actions, in this order. An action whose content is the same keeps its step, with its results
    /// and run. Returns why nothing was changed, or null. Nothing runs.
    /// </summary>
    /// <param name="served">The actions as Claude reads them, whose SQL may be masked or cut.</param>
    internal string? ApplyClaudeUpdate(ProposedHeader header, IReadOnlyList<ProposedAction> actions,
        IReadOnlyDictionary<Guid, ClaudeActionInfo> served)
    {
        var target = new List<(ActionCardViewModel Card, string? Mark)>();
        var used = new HashSet<ActionCardViewModel>();
        int added = 0, changed = 0;
        foreach (var action in actions)
        {
            if (action.Id is null)
            {
                var card = NewCard(action, Guid.NewGuid(), new ActionCard(action.Label, Kept(action.Description, null), action.Connection.Id,
                    action.Connection.Name, action.Sql!)
                {
                    Section = Kept(action.Section, null), Icon = Kept(action.Icon, null), Note = Kept(action.Note, null),
                    Checks = action.Checks is { IsEmpty: false } rules ? rules : null,
                });
                target.Add((card, NewMark));
                added++;
                continue;
            }
            if (Cards.FirstOrDefault(c => c.Id == action.Id) is not { } old || !used.Add(old))
                return "An action id is unknown or given twice: read the tab again with get_active_tab.";
            var description = Kept(action.Description, old.Description);
            var section = Kept(action.Section, old.Section);
            var icon = Kept(action.Icon, old.Source.Icon);
            var note = Kept(action.Note, old.Note);
            var sql = action.Sql ?? old.Sql;
            var copy = served[old.Id];
            var asServed = MainViewModel.Visible(copy.Sql, keepLines: true);
            // The served copy sent back means "unchanged": it must not replace the SQL it stands for.
            if (sql.TrimEnd() == asServed.TrimEnd()) sql = old.Sql;
            var checks = action.Checks ?? old.Checks ?? ActionChecks.None;
            var same = checks.Equals(old.Checks ?? ActionChecks.None) && action.Label == old.Label && sql == old.Sql && action.Connection.Id == old.BoundId
                       && Same(description, old.Description) && Same(section, old.Section) && icon == old.Source.Icon && Same(note, old.Note);
            if (same)
            {
                target.Add((old, old.ChangeMark));
                continue;
            }
            if (old.IsRunning) return Running(old);
            if (sql != old.Sql && copy.SqlCut)
                return $"The SQL of \"{old.Label}\" is too long to be read whole, so it was cut and cannot be changed: leave 'sql' out to keep it.";
            if (sql != old.Sql && asServed != old.Sql && sql.Contains(SecretScrubber.Mask, StringComparison.Ordinal))
                return $"The SQL of \"{old.Label}\" holds a stored secret that reads as {SecretScrubber.Mask}: leave 'sql' out to keep it, or send SQL without {SecretScrubber.Mask}.";
            // A long SQL comes to Claude cut: sending that back would silently drop its end.
            if (sql.Length < old.Sql.Length && old.Sql.Length > 1_000 && old.Sql.StartsWith(sql.TrimEnd(), StringComparison.Ordinal))
                return $"The SQL of \"{old.Label}\" is only the start of the one there is: leave 'sql' out to keep it.";
            var replacement = NewCard(action, old.Id, new ActionCard(action.Label, description, action.Connection.Id, action.Connection.Name, sql)
            {
                Section = section, Icon = icon, Note = note, ShowSql = old.IsSqlVisible, Height = old.StepHeight, Minimised = old.IsMinimised,
                Checks = checks is { IsEmpty: false } ? checks : null,
            });
            target.Add((replacement, old.ChangeMark == NewMark ? NewMark : ChangedMark));
            changed++;
        }
        var removed = Cards.Where(c => !used.Contains(c)).ToList();
        if (removed.FirstOrDefault(c => c.IsRunning) is { } busy) return Running(busy);

        var newTitle = header.Title ?? _sheetTitle;
        var intro = Kept(header.Description, Description);
        var sheetIcon = Kept(header.Icon, Icon);
        var moved = newTitle != _sheetTitle || intro != Description || sheetIcon != Icon || !target.Select(t => t.Card).SequenceEqual(Cards);
        if (added + changed + removed.Count == 0 && !moved) return null;

        _previous = new Previous(_sheetTitle, Description, Icon, FromClaude, Cards.Select(c => (c, c.ChangeMark)).ToList());
        Show(newTitle, intro, sheetIcon, fromClaude: true, target);
        ClaudeChangeSummary = Summary(added, changed, removed);
        return null;
    }

    // Left out keeps what there is; empty removes it.
    private static string? Kept(string? proposed, string? current) => proposed switch
    {
        null => current,
        "" => null,
        _ => proposed,
    };

    private static bool Same(string? a, string? b) => (a?.Trim() ?? "") == (b?.Trim() ?? "");

    private static string Running(ActionCardViewModel card) =>
        $"\"{card.Label}\" is running: it cannot be changed or removed until it ends. Nothing was changed.";

    private ActionCardViewModel NewCard(ProposedAction action, Guid id, ActionCard card) =>
        new(card, action.Connection, _hooks) { Id = id };

    private static string Summary(int added, int changed, IReadOnlyList<ActionCardViewModel> removed)
    {
        var parts = new List<string>();
        if (added > 0) parts.Add($"{added} new");
        if (changed > 0) parts.Add($"{changed} changed");
        if (removed.Count > 0) parts.Add("removed " + string.Join(", ", removed.Select(c => $"\"{c.Label}\"")));
        return parts.Count == 0 ? "Claude changed the order or the header of this tab."
            : $"Claude changed this tab: {string.Join(", ", parts)}. Nothing was run.";
    }

    /// <summary>Back to the tab as it was before the last update, with the results its steps had.</summary>
    [RelayCommand]
    private void UndoClaudeChanges()
    {
        if (_previous is not { } previous) return;
        var kept = previous.Cards.Select(c => c.Card).ToHashSet();
        if (Cards.FirstOrDefault(c => c.IsRunning && !kept.Contains(c)) is { } busy)
        {
            _hooks.Status.Error($"Cannot undo: \"{busy.Label}\" is running. Stop it or wait, then undo.");
            return;
        }
        _previous = null;
        Show(previous.Title, previous.Description, previous.Icon, previous.FromClaude, previous.Cards);
        ClaudeChangeSummary = null;
        OnPropertyChanged(nameof(CanUndoClaude));
    }

    /// <summary>Accepts the changes: the marks and the undo go.</summary>
    [RelayCommand]
    private void KeepClaudeChanges()
    {
        foreach (var card in Cards) card.ChangeMark = null;
        _previous = null;
        ClaudeChangeSummary = null;
        OnPropertyChanged(nameof(CanUndoClaude));
    }

    private void Show(string title, string? description, string? icon, bool fromClaude,
        IReadOnlyList<(ActionCardViewModel Card, string? Mark)> target)
    {
        _sheetTitle = title;
        Description = description;
        Icon = icon;
        FromClaude = fromClaude;

        var wanted = target.Select(t => t.Card).ToHashSet();
        foreach (var gone in Cards.Where(c => !wanted.Contains(c)).ToList()) Cards.Remove(gone);
        for (var i = 0; i < target.Count; i++)
        {
            var (card, mark) = target[i];
            var at = Cards.IndexOf(card);
            if (at < 0) Cards.Insert(i, card);
            else if (at != i) Cards.Move(at, i);
            card.ChangeMark = mark;
        }
        Refresh();
        foreach (var name in new[] { nameof(Title), nameof(Heading), nameof(Hint), nameof(FromClaude), nameof(IconKey) }) OnPropertyChanged(name);
        OnLayoutChanged();
        FlushPersist();
    }
}
