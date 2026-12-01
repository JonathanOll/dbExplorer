namespace DbExplorer.Core.Shortcuts;

/// <summary>Another command that already holds a gesture. <see cref="Reserved"/> is true for a fixed command: it cannot be taken.</summary>
public sealed record Conflict(ShortcutCommand With, bool Reserved);

/// <summary>A named set of bindings: for each listed command, its complete gesture list (empty = unassigned).</summary>
public sealed record ShortcutPreset(string Name, IReadOnlyDictionary<string, string[]> Entries);

/// <summary>
/// The shortcuts in force: the catalogue defaults with the user's overrides on top. Immutable, every edit returns a new map.
/// Edits never validate (<see cref="GestureRules"/> is the caller's job) and only accept rebindable ids. The indexes are built
/// once per map, so <see cref="Resolve"/> is a dictionary lookup on the key-press path.
/// </summary>
public sealed class KeyBindingMap
{
    private static readonly int ScopeCount = Enum.GetValues<ShortcutScope>().Length;

    private readonly Dictionary<string, Gesture[]> _overrides;
    private readonly Dictionary<Gesture, List<ShortcutCommand>> _holders = [];
    private readonly Dictionary<Gesture, string>[] _byScope;

    /// <summary>
    /// Unknown or fixed ids and unparsable gestures are ignored (an entry with nothing parsable left is ignored too, rather than
    /// silently unassigning the command). A list equal to the command's defaults is not an override.
    /// </summary>
    public KeyBindingMap(IReadOnlyDictionary<string, string[]>? overrides)
        : this(Parse(overrides))
    {
    }

    private KeyBindingMap(Dictionary<string, Gesture[]> overrides)
    {
        _overrides = Normalise(overrides);
        Overrides = _overrides.ToDictionary(o => o.Key, o => o.Value.Select(g => g.ToString()).ToArray(), StringComparer.Ordinal);

        foreach (var command in ShortcutCatalogue.All)
            foreach (var gesture in GesturesOf(command.Id))
            {
                if (!_holders.TryGetValue(gesture, out var list)) _holders[gesture] = list = [];
                list.Add(command);
            }

        _byScope = new Dictionary<Gesture, string>[ScopeCount];
        for (var i = 0; i < ScopeCount; i++) _byScope[i] = [];
        foreach (var (gesture, commands) in _holders)
            foreach (var command in commands)
            {
                // A fixed key wins when a loose edit left two commands on one gesture of a scope.
                var scope = _byScope[(int)command.Scope];
                if (!command.Rebindable || !scope.ContainsKey(gesture)) scope[gesture] = command.Id;
            }
    }

    /// <summary>Only the real overrides, as canonical gesture strings; an empty list is kept (the command is unassigned).</summary>
    public IReadOnlyDictionary<string, string[]> Overrides { get; }

    public IReadOnlyList<Gesture> GesturesOf(string id)
    {
        if (_overrides.TryGetValue(id, out var own)) return own;
        return ShortcutCatalogue.Find(id)?.Defaults ?? [];
    }

    public bool IsCustomised(string id) => _overrides.ContainsKey(id);

    /// <summary>The command, rebindable or fixed, whose scope is exactly <paramref name="scope"/> and that has this gesture.</summary>
    public string? Resolve(ShortcutScope scope, Gesture gesture) => _byScope[(int)scope].GetValueOrDefault(gesture);

    /// <summary>Every other command that has <paramref name="gesture"/> in a scope overlapping the scope of <paramref name="id"/>.</summary>
    public IReadOnlyList<Conflict> Conflicts(string id, Gesture gesture)
    {
        var command = ShortcutCatalogue.Find(id) ?? throw Unknown(id);
        if (!_holders.TryGetValue(gesture, out var holders)) return [];
        return
        [
            .. holders
                .Where(h => h.Id != id && ShortcutScopes.Overlaps(command.Scope, h.Scope))
                .Select(h => new Conflict(h, !h.Rebindable)),
        ];
    }

    public KeyBindingMap Add(string id, Gesture gesture)
    {
        var edited = Edit(id);
        if (!edited[id].Contains(gesture)) edited[id] = [.. edited[id], gesture];
        return new KeyBindingMap(edited);
    }

    public KeyBindingMap Remove(string id, Gesture gesture)
    {
        var edited = Edit(id);
        edited[id] = [.. edited[id].Where(g => g != gesture)];
        return new KeyBindingMap(edited);
    }

    public KeyBindingMap Set(string id, IReadOnlyList<Gesture> gestures)
    {
        var edited = Edit(id);
        edited[id] = [.. gestures.Distinct()];
        return new KeyBindingMap(edited);
    }

    /// <summary>Adds the gesture to <paramref name="id"/> and removes it from every rebindable command in conflict; throws when a conflict is reserved.</summary>
    public KeyBindingMap TakeOver(string id, Gesture gesture)
    {
        var conflicts = Conflicts(id, gesture);
        if (conflicts.FirstOrDefault(c => c.Reserved) is { } reserved)
            throw new InvalidOperationException($"{gesture} is reserved by '{reserved.With.Id}'.");

        var edited = Edit(id);
        foreach (var conflict in conflicts)
        {
            var other = conflict.With.Id;
            edited[other] = [.. GesturesIn(edited, other).Where(g => g != gesture)];
        }
        if (!edited[id].Contains(gesture)) edited[id] = [.. edited[id], gesture];
        return new KeyBindingMap(edited);
    }

    /// <summary>Back to the defaults for this command; ignores conflicts.</summary>
    public KeyBindingMap Reset(string id)
    {
        var edited = Edit(id);
        edited.Remove(id);
        return new KeyBindingMap(edited);
    }

    public KeyBindingMap ResetAll() => new(new Dictionary<string, Gesture[]>());

    /// <summary>Clears every override, then gives each entry's command exactly its listed gestures, taking them from the others in order.</summary>
    public KeyBindingMap ApplyPreset(ShortcutPreset preset)
    {
        var map = ResetAll();
        foreach (var (id, texts) in preset.Entries)
        {
            if (ShortcutCatalogue.Find(id) is not { Rebindable: true }) continue;
            map = map.Set(id, []);
            foreach (var text in texts)
                if (Gesture.TryParse(text, out var gesture)) map = map.TakeOver(id, gesture);
        }
        return map;
    }

    // A copy of the overrides in which `id` has an explicit list, ready to be changed.
    private Dictionary<string, Gesture[]> Edit(string id)
    {
        if (ShortcutCatalogue.Find(id) is not { Rebindable: true }) throw Unknown(id);
        var edited = new Dictionary<string, Gesture[]>(_overrides, StringComparer.Ordinal);
        edited[id] = [.. GesturesIn(edited, id)];
        return edited;
    }

    private static Gesture[] GesturesIn(Dictionary<string, Gesture[]> overrides, string id) =>
        overrides.TryGetValue(id, out var own) ? own : [.. ShortcutCatalogue.Find(id)!.Defaults];

    private static ArgumentException Unknown(string id) => new($"No rebindable shortcut command '{id}'.", nameof(id));

    private static Dictionary<string, Gesture[]> Parse(IReadOnlyDictionary<string, string[]>? overrides)
    {
        var parsed = new Dictionary<string, Gesture[]>(StringComparer.Ordinal);
        if (overrides is null) return parsed;
        foreach (var (id, texts) in overrides)
        {
            if (ShortcutCatalogue.Find(id) is not { Rebindable: true } || texts is null) continue;
            var gestures = new List<Gesture>();
            foreach (var text in texts)
                if (Gesture.TryParse(text, out var gesture) && !gestures.Contains(gesture)) gestures.Add(gesture);
            if (gestures.Count == 0 && texts.Length > 0) continue;
            parsed[id] = [.. gestures];
        }
        return parsed;
    }

    private static Dictionary<string, Gesture[]> Normalise(Dictionary<string, Gesture[]> overrides)
    {
        var kept = new Dictionary<string, Gesture[]>(StringComparer.Ordinal);
        foreach (var (id, gestures) in overrides)
            if (!gestures.SequenceEqual(ShortcutCatalogue.Find(id)!.Defaults)) kept[id] = gestures;
        return kept;
    }
}
