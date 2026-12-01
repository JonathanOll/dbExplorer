using System.ComponentModel;
using Avalonia.Input;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Settings;

/// <summary>
/// The shortcuts in force, over the live <see cref="SettingsService"/>: key presses are resolved to a command id, labels are
/// read from here, and the settings page edits through the mutators (each one writes the overrides back to the settings, which
/// persists them). The lookup is built on first use, never at start-up, and rebuilt when the overrides change.
/// </summary>
public sealed class KeyBindingService
{
    private sealed record Holder(SettingsService Settings, KeyBindingService Service);

    // One immutable snapshot per build: a key press on the UI thread and a settings change on another see a whole lookup or none.
    private sealed class Lookup(KeyBindingMap map, Dictionary<(Key, KeyModifiers), string>[] byScope)
    {
        public KeyBindingMap Map { get; } = map;
        public Dictionary<(Key, KeyModifiers), string>[] ByScope { get; } = byScope;
    }

    private static readonly object CurrentGate = new();
    private static volatile Holder? _holder;

    private readonly SettingsService _settings;
    private readonly object _gate = new();
    private KeyBindingSettings _published;
    private volatile Lookup? _lookup;

    public KeyBindingService(SettingsService settings)
    {
        _settings = settings;
        _published = settings.Current.KeyBindings;
        Texts = new LabelSource(this);
        settings.Changed += OnSettingsChanged;
    }

    /// <summary>
    /// The service over <c>SettingsService.Instance</c>, created on first use and again when that instance was replaced (tests
    /// swap it). Setting it pins a service for the current instance.
    /// </summary>
    public static KeyBindingService Current
    {
        get
        {
            var instance = SettingsService.Instance;
            if (_holder is { } holder && ReferenceEquals(holder.Settings, instance)) return holder.Service;
            lock (CurrentGate)
            {
                if (_holder is { } again && ReferenceEquals(again.Settings, instance)) return again.Service;
                var service = new KeyBindingService(instance);
                _holder = new Holder(instance, service);
                return service;
            }
        }
        set => _holder = new Holder(SettingsService.Instance, value);
    }

    /// <summary>Raised only when the overrides changed (not for any other setting), on the thread that changed the settings.</summary>
    public event Action? Changed;

    /// <summary>The defaults with the user's overrides on top.</summary>
    public KeyBindingMap Map => GetLookup().Map;

    /// <summary>
    /// Labels as a bindable indexer: <c>{Binding Texts[view.navigator]}</c> shows the first gesture and updates when the
    /// bindings change.
    /// </summary>
    public LabelSource Texts { get; }

    /// <summary>
    /// The command of this scope that has this key press, or null. A dictionary lookup that allocates nothing, so it is safe in a
    /// key handler.
    /// </summary>
    public string? Resolve(ShortcutScope scope, Key key, KeyModifiers mods) =>
        (_lookup ?? GetLookup()).ByScope[(int)scope].TryGetValue((key, mods), out var id) ? id : null;

    public IReadOnlyList<Gesture> GesturesOf(string id) => Map.GesturesOf(id);

    /// <summary>The first gesture as US text ("Ctrl+Shift+K"), or null when the command has none.</summary>
    public string? Label(string id) => Map.GesturesOf(id) is { Count: > 0 } gestures ? GestureKeys.UsText(gestures[0]) : null;

    /// <summary>Every gesture as US text, for the settings page.</summary>
    public IReadOnlyList<string> Labels(string id) => [.. Map.GesturesOf(id).Select(GestureKeys.UsText)];

    // The mutators throw ArgumentException for an unknown or fixed id (callers check first) and TakeOver throws when a conflict
    // is reserved. Each returns whether the settings could be saved (the change is applied in memory either way).

    public bool Add(string id, Gesture gesture) => Edit(map => map.Add(id, GestureKeys.Canonical(gesture)));

    public bool Remove(string id, Gesture gesture) => Edit(map => map.Remove(id, gesture));

    public bool TakeOver(string id, Gesture gesture) => Edit(map => map.TakeOver(id, GestureKeys.Canonical(gesture)));

    public bool Reset(string id) => Edit(map => map.Reset(id));

    public bool ResetAll() => Edit(map => map.ResetAll());

    public bool ApplyPreset(ShortcutPreset preset) => Edit(map => map.ApplyPreset(preset));

    // The new map is computed from the settings the update starts from, not from a snapshot that may be one change behind.
    private bool Edit(Func<KeyBindingMap, KeyBindingMap> change) =>
        _settings.Update(s => s with { KeyBindings = new KeyBindingSettings { Overrides = ToOverrides(change(new KeyBindingMap(s.KeyBindings.Overrides))) } });

    private static Dictionary<string, string[]> ToOverrides(KeyBindingMap map)
    {
        var overrides = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (id, texts) in map.Overrides)
            overrides[id] = [.. texts.Select(t => Gesture.TryParse(t, out var g) ? GestureKeys.Canonical(g).ToString() : t)];
        return overrides;
    }

    private void OnSettingsChanged(AppSettings next)
    {
        lock (_gate)
        {
            if (next.KeyBindings.Equals(_published)) return;
            _published = next.KeyBindings;
            _lookup = null;
        }
        Changed?.Invoke();
        Texts.Refresh();
    }

    private Lookup GetLookup()
    {
        if (_lookup is { } built) return built;
        lock (_gate) return _lookup ??= Build(new KeyBindingMap(_published.Overrides));
    }

    private static Lookup Build(KeyBindingMap map)
    {
        var scopes = Enum.GetValues<ShortcutScope>();
        var byScope = new Dictionary<(Key, KeyModifiers), string>[scopes.Length];
        for (var i = 0; i < byScope.Length; i++) byScope[i] = [];

        foreach (var command in ShortcutCatalogue.All)
            foreach (var gesture in map.GesturesOf(command.Id))
            {
                // A key name that is not an Avalonia key can never be pressed: skip it. When two commands share a gesture the
                // map already decided who owns it (a fixed key wins), so only the owner is indexed.
                if (!GestureKeys.TryToAvalonia(gesture, out var key, out var mods)) continue;
                if (map.Resolve(command.Scope, gesture) != command.Id) continue;
                byScope[(int)command.Scope].TryAdd((key, mods), command.Id);
            }
        return new Lookup(map, byScope);
    }

    /// <summary>An indexer by command id that says when the bindings change, so an <c>[id]</c> binding refreshes.</summary>
    public sealed class LabelSource : INotifyPropertyChanged
    {
        // "Item", not WPF's "Item[]": an Avalonia indexer binding ignores the latter (ShortcutLabelsTests.TheDottedIndexer_BindsAndRefreshes).
        private static readonly PropertyChangedEventArgs ItemArgs = new("Item");

        private readonly KeyBindingService _owner;

        internal LabelSource(KeyBindingService owner) => _owner = owner;

        public event PropertyChangedEventHandler? PropertyChanged;

        public string? this[string id] => _owner.Label(id);

        internal void Refresh() => PropertyChanged?.Invoke(this, ItemArgs);
    }
}
