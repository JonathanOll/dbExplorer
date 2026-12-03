using DbExplorer.Core.Config;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Tests;

public class AppSettingsTests : IDisposable
{
    [Fact]
    public void AutoCloseBrackets_IsOnByDefault_AndSwitchedOffSurvivesAReload()
    {
        var store = new ConfigStore(ConfigPath, new PlainProtector());
        Assert.True(store.Load().Settings.Editor.AutoCloseBrackets);

        store.Save(AppConfig.Empty() with { Settings = new() { Editor = new() { AutoCloseBrackets = false } } });

        Assert.False(store.Load().Settings.Editor.AutoCloseBrackets);
    }

    [Fact]
    public void CompletionPageSize_SurvivesAReload()
    {
        var store = new ConfigStore(ConfigPath, new PlainProtector());

        store.Save(AppConfig.Empty() with { Settings = new() { Editor = new() { CompletionPageSize = 50 } } });

        Assert.Equal(50, store.Load().Settings.Editor.CompletionPageSize);
    }

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbExplorer-settings-" + Guid.NewGuid().ToString("N"));
    private string ConfigPath => Path.Combine(_dir, "config.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private sealed class PlainProtector : ISecretProtector
    {
        public string Protect(string plain) => plain + "#";
        public string Unprotect(string protectedValue) => protectedValue[..^1];
    }

    [Fact]
    public void Defaults_AreTheDocumentedOnes()
    {
        var s = new AppSettings();

        Assert.Equal(ThemeChoice.System, s.Appearance.Theme);
        Assert.Equal(100, s.Appearance.UiScalePercent);
        Assert.Equal(AccentPreset.Blue, s.Appearance.Accent);
        Assert.Equal(28, s.Appearance.RowHeight);
        Assert.Equal("", s.Editor.FontFamily);
        Assert.Equal(13, s.Editor.FontSize);
        Assert.True(s.Editor.LineNumbers);
        Assert.False(s.Editor.WordWrap);
        Assert.Equal(4, s.Editor.TabSize);
        Assert.Equal(200, s.Editor.CompletionPageSize);
        Assert.Equal(12.5, s.Results.GridFontSize);
        Assert.True(s.Results.Zebra);
        Assert.Equal(1000, s.Results.DefaultRowLimit);
        Assert.Equal("NULL", s.Results.NullLabel);
        Assert.Equal(200, s.Results.MaxCellLength);
    }

    [Theory]
    [InlineData(GridDensity.Comfortable, 28)]
    [InlineData(GridDensity.Compact, 24)]
    [InlineData(GridDensity.Spacious, 32)]
    public void Density_SetsTheRowHeight(GridDensity density, double height) =>
        Assert.Equal(height, new AppearanceSettings { Density = density }.RowHeight);

    [Fact]
    public void Normalized_ClampsBadValues()
    {
        var bad = new AppSettings
        {
            Appearance = new() { UiScalePercent = 400, Theme = (ThemeChoice)42, Accent = (AccentPreset)99 },
            Editor = new() { FontSize = 3, TabSize = 5, FontFamily = "  Cascadia Mono ", CompletionPageSize = 3 },
            Results = new() { GridFontSize = double.NaN, DefaultRowLimit = -4, MaxCellLength = 5, NullText = (NullDisplay)9 },
        }.Normalized();

        Assert.Equal(150, bad.Appearance.UiScalePercent);
        Assert.Equal(ThemeChoice.System, bad.Appearance.Theme);
        Assert.Equal(AccentPreset.Blue, bad.Appearance.Accent);
        Assert.Equal(10, bad.Editor.FontSize);
        Assert.Equal(4, bad.Editor.TabSize);
        Assert.Equal("Cascadia Mono", bad.Editor.FontFamily);
        Assert.Equal(EditorSettings.MinCompletionPageSize, bad.Editor.CompletionPageSize);
        Assert.Equal(EditorSettings.MaxCompletionPageSize, (new EditorSettings { CompletionPageSize = 1_000_000 }).Normalized().CompletionPageSize);
        Assert.Equal(12.5, bad.Results.GridFontSize);
        Assert.Equal(1, bad.Results.DefaultRowLimit);
        Assert.Equal(20, bad.Results.MaxCellLength);
        Assert.Equal(NullDisplay.Null, bad.Results.NullText);
    }

    [Fact]
    public void Data_DefaultsAndClamps()
    {
        var s = new AppSettings();
        Assert.Equal(100, s.Data.ScanConfirmMegabytes);
        Assert.False(s.Data.ReloadRestoredQueries);

        Assert.Equal(0, new AppSettings { Data = new() { ScanConfirmMegabytes = -5 } }.Normalized().Data.ScanConfirmMegabytes);
        Assert.Equal(1_000_000, new AppSettings { Data = new() { ScanConfirmMegabytes = 2_000_000 } }.Normalized().Data.ScanConfirmMegabytes);
        Assert.Equal(new DataSettings(), (new AppSettings { Data = null! }).Normalized().Data);
    }

    [Fact]
    public void KeyBindings_DefaultToNoOverrides()
    {
        var s = new AppSettings();

        Assert.NotNull(s.KeyBindings);
        Assert.Empty(s.KeyBindings.Overrides);
    }

    [Fact]
    public void KeyBindings_Normalized_DropsUnknownIds_BadGestures_Duplicates_KeepsEmptyList()
    {
        var settings = new AppSettings
        {
            KeyBindings = new()
            {
                Overrides = new()
                {
                    ["go.table"] = ["ctrl+p", "Ctrl+P", "Shift+Ctrl+P", "not a gesture", "", "Ctrl+Ctrl+Q", null!],
                    ["app.shortcuts"] = [],
                    ["no.such.command"] = ["Ctrl+Q"],
                    ["script.run-all"] = null!,
                },
            },
        }.Normalized();

        var overrides = settings.KeyBindings.Overrides;
        Assert.Equal(["app.shortcuts", "go.table", "script.run-all"], overrides.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["Ctrl+P", "Ctrl+Shift+P"], overrides["go.table"]);   // canonical text, no duplicate
        Assert.Empty(overrides["app.shortcuts"]);                          // "unbound" is kept
        Assert.Empty(overrides["script.run-all"]);
        Assert.False(overrides.ContainsKey("GO.TABLE"));                   // ordinal keys
    }

    [Fact]
    public void KeyBindings_Normalized_ToleratesNullSectionAndNullDictionary()
    {
        Assert.Empty(new AppSettings { KeyBindings = null! }.Normalized().KeyBindings.Overrides);
        Assert.Empty(new AppSettings { KeyBindings = new() { Overrides = null! } }.Normalized().KeyBindings.Overrides);
    }

    [Fact]
    public void KeyBindings_Normalized_ReturnsACopy_TheSourceIsNotMutated()
    {
        var source = new KeyBindingSettings { Overrides = new() { ["go.table"] = ["ctrl+p"], ["bogus"] = ["Ctrl+Q"] } };

        var normalized = source.Normalized();

        Assert.NotSame(source.Overrides, normalized.Overrides);
        Assert.Equal(2, source.Overrides.Count);
        Assert.Equal(["ctrl+p"], source.Overrides["go.table"]);
    }

    [Fact]
    public void KeyBindings_Equality_IsByContent()
    {
        KeyBindingSettings Make(params (string Id, string[] Gestures)[] items) =>
            new() { Overrides = items.ToDictionary(i => i.Id, i => i.Gestures) };

        var a = Make(("go.table", ["Ctrl+P"]), ("app.shortcuts", []));
        var b = Make(("app.shortcuts", []), ("go.table", ["Ctrl+P"]));

        Assert.True(a == b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(new AppSettings { KeyBindings = a } == new AppSettings { KeyBindings = b });
        Assert.True(new KeyBindingSettings() == new KeyBindingSettings());

        Assert.False(a == Make(("go.table", ["Ctrl+O"]), ("app.shortcuts", [])));
        Assert.False(a == Make(("go.table", ["Ctrl+P"])));
        Assert.False(a == Make(("go.table", ["Ctrl+P", "Ctrl+O"]), ("app.shortcuts", [])));
        Assert.False(a == Make(("go.table", ["Ctrl+P"]), ("app.shortcuts", ["F1"])));
        Assert.False(a == Make(("go.table", ["Ctrl+P"]), ("other", [])));
        Assert.False(a.Equals(null));
    }

    [Fact]
    public void ConfigStore_RoundTripsTheSettings()
    {
        var store = new ConfigStore(ConfigPath, new PlainProtector());
        var config = AppConfig.Empty();
        config.Settings = new AppSettings
        {
            Appearance = new() { Theme = ThemeChoice.Dark, UiScalePercent = 125, Accent = AccentPreset.Teal, Density = GridDensity.Compact },
            Editor = new() { FontFamily = "Consolas", FontSize = 15, WordWrap = true, TabSize = 2, ShowWhitespace = true },
            Results = new() { Zebra = false, NullText = NullDisplay.Empty, ThousandsSeparator = true, DateFormat = DateDisplay.Locale },
        };
        store.Save(config);

        var loaded = store.Load().Settings;

        Assert.Equal(config.Settings, loaded);
        Assert.Contains("\"Theme\": \"Dark\"", File.ReadAllText(ConfigPath));   // readable enum names, not numbers
    }

    [Fact]
    public void OldConfigWithoutSettings_LoadsTheDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """{ "Folders": [], "Connections": [], "VirtualKeys": {}, "AutoUpdateCheck": false }""");

        var config = new ConfigStore(ConfigPath, new PlainProtector()).Load();

        Assert.Equal(new AppSettings(), config.Settings);
        Assert.False(config.AutoUpdateCheck);
    }

    [Fact]
    public void ConfigWithNullOrOutOfRangeSettings_LoadsSafeValues()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """
            { "Folders": [], "Connections": [], "VirtualKeys": {},
              "Settings": { "Appearance": null, "Editor": { "FontSize": 999, "TabSize": 3 }, "Results": { "DefaultRowLimit": 0 } } }
            """);

        var s = new ConfigStore(ConfigPath, new PlainProtector()).Load().Settings;

        Assert.Equal(new AppearanceSettings(), s.Appearance);
        Assert.Equal(24, s.Editor.FontSize);
        Assert.Equal(4, s.Editor.TabSize);
        Assert.Equal(1, s.Results.DefaultRowLimit);
    }

    [Fact]
    public void SavingSettings_DoesNotTouchTheOtherConfigFields()
    {
        var store = new ConfigStore(ConfigPath, new PlainProtector());
        var config = AppConfig.Empty();
        config.Folders.Add("Prod");
        config.DbUpdatePath = @"C:\dbupdate";
        config.ShowGroups = false;
        store.Save(config);

        var loaded = store.Load();
        loaded.Settings = new AppSettings { Appearance = new() { Theme = ThemeChoice.Light } };
        store.Save(loaded);
        var again = store.Load();

        Assert.Equal(["Prod"], again.Folders);
        Assert.Equal(@"C:\dbupdate", again.DbUpdatePath);
        Assert.False(again.ShowGroups);
        Assert.Equal(ThemeChoice.Light, again.Settings.Appearance.Theme);
    }
}
