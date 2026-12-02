using Avalonia.Input;
using DbExplorer.App.Settings;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.Tests;

/// <summary>The key binding service: the defaults and the user's overrides as one lookup over the live settings.</summary>
[Collection(GlobalSettingsCollection.Name)]
public class KeyBindingServiceTests : IDisposable
{
    private readonly SettingsService _original = SettingsService.Instance;
    private readonly SettingsService _settings = new(new AppSettings());
    private readonly KeyBindingService _service;

    public KeyBindingServiceTests() => _service = new KeyBindingService(_settings);

    public void Dispose()
    {
        SettingsService.Instance = _original;
    }

    private static AppSettings WithOverrides(AppSettings s, string id, params string[] gestures) =>
        s with { KeyBindings = new KeyBindingSettings { Overrides = new() { [id] = gestures } } };

    [Fact]
    public void Resolve_UsesTheDefaults()
    {
        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
        Assert.Null(_service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Shift));
    }

    [Fact]
    public void Resolve_FollowsAnOverride_AndTheOldGestureIsFree()
    {
        _settings.Update(s => WithOverrides(s, "view.navigator", "Ctrl+Alt+B"));

        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Null(_service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
    }

    [Fact]
    public void Unassigned_ResolvesNothing_AndLabelIsNull()
    {
        _settings.Update(s => WithOverrides(s, "view.navigator"));

        Assert.Null(_service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
        Assert.Null(_service.Label("view.navigator"));
        Assert.Empty(_service.Labels("view.navigator"));
        Assert.Empty(_service.GesturesOf("view.navigator"));
    }

    [Fact]
    public void Label_IsTheFirstGesture_InUsText()
    {
        Assert.Equal("Ctrl+Break", _service.Label("script.stop"));
        Assert.Equal("Ctrl+0", _service.Label("script.zoom-reset"));
        Assert.Equal("Ctrl+Shift+K", _service.Label("app.command-palette"));
        Assert.Equal(["Ctrl+Break", "Ctrl+Break"], _service.Labels("script.stop"));   // Ctrl+Pause and Ctrl+Cancel are one key cap
        Assert.Null(_service.Label("no.such.command"));
    }

    [Fact]
    public void Texts_IndexerIsBindable_AndRaisesItemChangedWhenTheBindingsChange()
    {
        var raised = new List<string?>();
        _service.Texts.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.Equal("Ctrl+B", _service.Texts["view.navigator"]);
        _service.Add("view.navigator", Gesture.Parse("Ctrl+Alt+B"));

        Assert.Equal(["Item"], raised);   // the name an Avalonia indexer binding listens to
        Assert.Equal("Ctrl+B", _service.Texts["view.navigator"]);
        Assert.Equal(["Ctrl+B", "Ctrl+Alt+B"], _service.Labels("view.navigator"));
    }

    [Fact]
    public void Mutators_PersistThroughSettings()
    {
        var saved = new List<AppSettings>();
        _settings.Persist = s => { saved.Add(s); return true; };
        var changed = 0;
        _service.Changed += () => changed++;

        Assert.True(_service.Add("view.navigator", Gesture.Parse("Ctrl+Alt+B")));

        Assert.Equal(1, changed);
        var persisted = Assert.Single(saved).KeyBindings.Overrides;
        Assert.Equal(["Ctrl+B", "Ctrl+Alt+B"], persisted["view.navigator"]);

        _service.Remove("view.navigator", Gesture.Parse("Ctrl+B"));
        Assert.Equal(["Ctrl+Alt+B"], saved[^1].KeyBindings.Overrides["view.navigator"]);

        _service.TakeOver("go.table", Gesture.Parse("Ctrl+Alt+B"));
        Assert.Equal(["Ctrl+T", "Ctrl+Alt+B"], saved[^1].KeyBindings.Overrides["go.table"]);
        Assert.Empty(saved[^1].KeyBindings.Overrides["view.navigator"]);

        _service.Reset("go.table");
        Assert.DoesNotContain("go.table", saved[^1].KeyBindings.Overrides.Keys);

        _service.ResetAll();
        Assert.Empty(saved[^1].KeyBindings.Overrides);
        Assert.Equal(5, changed);
    }

    [Fact]
    public void Mutators_DoNotMutateTheOldSettings()
    {
        var before = _settings.Current.KeyBindings;

        _service.Add("view.navigator", Gesture.Parse("Ctrl+Alt+B"));

        Assert.Empty(before.Overrides);
        Assert.NotSame(before, _settings.Current.KeyBindings);
    }

    [Fact]
    public void ApplyPreset_WritesTheEntries()
    {
        var preset = new ShortcutPreset("test", new Dictionary<string, string[]> { ["view.navigator"] = ["Ctrl+Alt+B"] });

        _service.ApplyPreset(preset);

        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Null(_service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
    }

    [Fact]
    public void Mutators_SurfaceUnknownAndFixedIds()
    {
        Assert.Throws<ArgumentException>(() => _service.Add("no.such.command", Gesture.Parse("Ctrl+Alt+B")));
        var fixedId = ShortcutCatalogue.Fixed.First(c => c.Defaults.Count > 0).Id;
        Assert.Throws<ArgumentException>(() => _service.Add(fixedId, Gesture.Parse("Ctrl+Alt+B")));
    }

    [Fact]
    public void Mutators_WriteTheCanonicalKeyName()
    {
        _service.Add("view.navigator", Gesture.Parse("Ctrl+oemquestion"));

        Assert.Contains("Ctrl+OemQuestion", _settings.Current.KeyBindings.Overrides["view.navigator"]);
        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.OemQuestion, KeyModifiers.Control));
    }

    [Fact]
    public void SettingsChangeFromElsewhere_RebuildsTheLookup()
    {
        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
        var changed = 0;
        _service.Changed += () => changed++;

        _settings.Update(s => WithOverrides(s, "view.navigator", "Ctrl+Alt+B"));

        Assert.Equal(1, changed);
        Assert.Null(_service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Equal("Ctrl+Alt+B", _service.Label("view.navigator"));
    }

    [Fact]
    public void UnrelatedSettingsChange_DoesNotRaiseChanged()
    {
        var changed = 0;
        _service.Changed += () => changed++;

        _settings.Update(s => s with { Editor = s.Editor with { FontSize = s.Editor.FontSize + 1 } });
        _settings.Update(s => WithOverrides(s, "view.navigator", "Ctrl+Alt+B"));
        _settings.Update(s => WithOverrides(s with { Editor = s.Editor with { WordWrap = !s.Editor.WordWrap } }, "view.navigator", "Ctrl+Alt+B"));

        Assert.Equal(1, changed);
    }

    [Fact]
    public void Resolve_DoesNotAllocate()
    {
        _settings.Update(s => WithOverrides(s, "view.navigator", "Ctrl+Alt+B"));
        _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt);
            _service.Resolve(ShortcutScope.ScriptEditor, Key.F5, KeyModifiers.None);
            _service.Resolve(ShortcutScope.Grid, Key.A, KeyModifiers.Shift);
        }
        var after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }

    [Fact]
    public void Resolve_KeepsScopesApart()
    {
        Assert.Equal("script.run-all", _service.Resolve(ShortcutScope.ScriptEditor, Key.F5, KeyModifiers.None));
        Assert.Equal("table.reload", _service.Resolve(ShortcutScope.TableTab, Key.F5, KeyModifiers.None));
        Assert.Null(_service.Resolve(ShortcutScope.Global, Key.F5, KeyModifiers.None));
    }

    [Fact]
    public void Current_FollowsASwappedSettingsInstance()
    {
        SettingsService.Instance = new SettingsService(WithOverrides(new AppSettings(), "view.navigator", "Ctrl+Alt+B"));
        var first = KeyBindingService.Current;
        Assert.Same(first, KeyBindingService.Current);
        Assert.Equal("view.navigator", first.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt));

        SettingsService.Instance = new SettingsService(new AppSettings());
        var second = KeyBindingService.Current;

        Assert.NotSame(first, second);
        Assert.Equal("view.navigator", second.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control));
    }

    [Theory]
    [InlineData("Ctrl+OemQuestion", Key.OemQuestion, KeyModifiers.Control)]
    [InlineData("Ctrl+oemquestion", Key.OemQuestion, KeyModifiers.Control)]
    [InlineData("Ctrl+NumPad0", Key.NumPad0, KeyModifiers.Control)]
    [InlineData("Shift+Alt+A", Key.A, KeyModifiers.Shift | KeyModifiers.Alt)]
    [InlineData("Ctrl+Win+F5", Key.F5, KeyModifiers.Control | KeyModifiers.Meta)]
    public void GestureKeys_RoundTrip(string text, Key key, KeyModifiers mods)
    {
        var gesture = Gesture.Parse(text);

        Assert.True(GestureKeys.TryToAvalonia(gesture, out var parsedKey, out var parsedMods));
        Assert.Equal(key, parsedKey);
        Assert.Equal(mods, parsedMods);
        Assert.Equal(gesture, GestureKeys.From(key, mods));
        Assert.Equal(key.ToString(), GestureKeys.From(key, mods).Key);
        Assert.Equal(new KeyGesture(key, mods), GestureKeys.ToKeyGesture(gesture));
    }

    [Theory]
    [InlineData("Ctrl+Bogus")]
    [InlineData("Ctrl+5")]
    [InlineData("Ctrl+999")]
    [InlineData("Ctrl+None")]
    public void GestureKeys_RejectsAKeyThatIsNotAnAvaloniaKey(string text)
    {
        var gesture = Gesture.Parse(text);

        Assert.False(GestureKeys.TryToAvalonia(gesture, out _, out _));
        Assert.Null(GestureKeys.ToKeyGesture(gesture));
        Assert.Equal(gesture.ToString(), GestureKeys.UsText(gesture));
    }

    [Fact]
    public void AGestureWithAnUnknownKey_IsSkippedInTheLookup()
    {
        _settings.Update(s => WithOverrides(s, "view.navigator", "Ctrl+Bogus", "Ctrl+Alt+B"));

        Assert.Equal("view.navigator", _service.Resolve(ShortcutScope.Global, Key.B, KeyModifiers.Control | KeyModifiers.Alt));
        Assert.Equal("Ctrl+Bogus", _service.Label("view.navigator"));
    }

    [Fact]
    public void UsText_UsesTheKeyCapNames()
    {
        Assert.Equal("Ctrl+Break", GestureKeys.UsText(Gesture.Parse("Ctrl+Pause")));
        Assert.Equal("Ctrl+0", GestureKeys.UsText(Gesture.Parse("Ctrl+D0")));
        Assert.Equal("Num +", GestureKeys.UsText(Gesture.Parse("Add")));
        Assert.Equal("Ctrl+/", GestureKeys.UsText(Gesture.Parse("Ctrl+OemQuestion")));
    }

    [Fact]
    public void EveryPresetGesture_IsAnAvaloniaKey_WithTheModifiersItNames()
    {
        // Core only holds key names: a typo such as "OemPeriode" would parse there and then never match a key press.
        foreach (var preset in ShortcutPresets.All)
            foreach (var (id, texts) in preset.Entries)
                foreach (var text in texts)
                    Assert.True(GestureKeys.TryToAvalonia(Gesture.Parse(text), out _, out _), $"{preset.Name} {id}: {text}");
    }

    [Fact]
    public void Canonical_KeepsEveryCatalogueDefaultAndPresetGesture_AsWritten()
    {
        // Avalonia names Key.Enter "Return" and Key.OemOpenBrackets "Oem4": the catalogue spells Enter and OemOpenBrackets, and Gesture
        // equality compares the name, so a gesture written another way would not meet the one it stands for.
        var texts = ShortcutCatalogue.All.SelectMany(c => c.Defaults).Select(g => g.ToString())
            .Concat(ShortcutPresets.All.SelectMany(p => p.Entries.Values.SelectMany(v => v)));
        foreach (var text in texts)
        {
            var gesture = Gesture.Parse(text);
            Assert.Equal(text, GestureKeys.Canonical(gesture).ToString(), StringComparer.Ordinal);
        }
    }

    [Theory]
    [InlineData(Key.Enter, KeyModifiers.Control, "Ctrl+Enter")]
    [InlineData(Key.Return, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+Enter")]
    [InlineData(Key.OemOpenBrackets, KeyModifiers.Control | KeyModifiers.Shift, "Ctrl+Shift+OemOpenBrackets")]
    [InlineData(Key.OemTilde, KeyModifiers.Control, "Ctrl+OemTilde")]
    public void From_WritesTheCatalogueSpellingOfAKeyWithAliases(Key key, KeyModifiers mods, string expected)
    {
        Assert.Equal(expected, GestureKeys.From(key, mods).ToString(), StringComparer.Ordinal);
        Assert.Equal(expected, GestureKeys.Canonical(Gesture.Parse(expected.Replace("Enter", "Return").Replace("OemOpenBrackets", "Oem4").Replace("OemTilde", "Oem3"))).ToString(), StringComparer.Ordinal);
    }

    [Fact]
    public void Canonical_GivesAllNamesOfOneKey_TheSameSpelling()
    {
        foreach (var group in Enum.GetNames<Key>().GroupBy(n => (int)Enum.Parse<Key>(n)))
        {
            var spellings = group.Select(n => GestureKeys.Canonical(new Gesture(n, GestureModifiers.Ctrl)).Key).Distinct().ToList();
            Assert.True(spellings.Count == 1, $"{string.Join("/", group)} -> {string.Join("/", spellings)}");
        }
    }
}
