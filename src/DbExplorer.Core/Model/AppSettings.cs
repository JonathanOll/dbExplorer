using DbExplorer.Core.Shortcuts;

namespace DbExplorer.Core.Model;

public enum ThemeChoice { System, Light, Dark }

public enum AccentPreset { Blue, Teal, Green, Orange, Pink, Purple }

public enum GridDensity { Comfortable, Compact, Spacious }

public enum NullDisplay { Null, Parenthesized, Empty }

public enum DateDisplay { Iso, Locale }

/// <summary>Look of the application: theme, scale, accent colour, density of the grids and the tree.</summary>
public sealed record AppearanceSettings
{
    public const int MinScalePercent = 90, MaxScalePercent = 150;

    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public int UiScalePercent { get; set; } = 100;
    public AccentPreset Accent { get; set; } = AccentPreset.Blue;
    public GridDensity Density { get; set; } = GridDensity.Comfortable;

    public AppearanceSettings Normalized() => this with
    {
        Theme = Enum.IsDefined(Theme) ? Theme : ThemeChoice.System,
        UiScalePercent = Math.Clamp(UiScalePercent, MinScalePercent, MaxScalePercent),
        Accent = Enum.IsDefined(Accent) ? Accent : AccentPreset.Blue,
        Density = Enum.IsDefined(Density) ? Density : GridDensity.Comfortable,
    };

    /// <summary>Row pitch in DIP of the data grid and the navigator tree.</summary>
    public double RowHeight => Density switch { GridDensity.Compact => 24, GridDensity.Spacious => 32, _ => 28 };
}

/// <summary>The SQL editor of script tabs. An empty <see cref="FontFamily"/> means the theme's mono font stack.</summary>
public sealed record EditorSettings
{
    public const double MinFontSize = 10, MaxFontSize = 24;
    public const int MinCompletionPageSize = 10, MaxCompletionPageSize = 5000;

    public string FontFamily { get; set; } = "";
    public double FontSize { get; set; } = 13;
    public bool LineNumbers { get; set; } = true;
    public bool WordWrap { get; set; }
    public bool ShowWhitespace { get; set; }
    public bool HighlightCurrentLine { get; set; } = true;
    public int TabSize { get; set; } = 4;

    /// <summary>Typing an opening bracket or quote also adds the closing one. Surrounding a selection works either way.</summary>
    public bool AutoCloseBrackets { get; set; } = true;

    /// <summary>Items the completion list shows at first; scrolling to its bottom loads as many more.</summary>
    public int CompletionPageSize { get; set; } = 200;

    public EditorSettings Normalized() => this with
    {
        FontFamily = (FontFamily ?? "").Trim(),
        CompletionPageSize = Math.Clamp(CompletionPageSize, MinCompletionPageSize, MaxCompletionPageSize),
        FontSize = double.IsFinite(FontSize) ? Math.Clamp(FontSize, MinFontSize, MaxFontSize) : 13,
        TabSize = TabSize is 2 or 4 or 8 ? TabSize : 4,
    };
}

/// <summary>Result grids and the display of values.</summary>
public sealed record ResultsSettings
{
    public const double MinGridFontSize = 9, MaxGridFontSize = 20;
    public const int MinRowLimit = 1, MaxRowLimit = 100_000, MinCellChars = 20, MaxCellChars = 2000;

    public double GridFontSize { get; set; } = 12.5;
    public bool Zebra { get; set; } = true;
    public int DefaultRowLimit { get; set; } = 1000;
    public NullDisplay NullText { get; set; } = NullDisplay.Null;
    public bool ThousandsSeparator { get; set; }
    public DateDisplay DateFormat { get; set; } = DateDisplay.Iso;
    public int MaxCellLength { get; set; } = 200;

    public ResultsSettings Normalized() => this with
    {
        GridFontSize = double.IsFinite(GridFontSize) ? Math.Clamp(GridFontSize, MinGridFontSize, MaxGridFontSize) : 12.5,
        DefaultRowLimit = Math.Clamp(DefaultRowLimit, MinRowLimit, MaxRowLimit),
        NullText = Enum.IsDefined(NullText) ? NullText : NullDisplay.Null,
        DateFormat = Enum.IsDefined(DateFormat) ? DateFormat : DateDisplay.Iso,
        MaxCellLength = Math.Clamp(MaxCellLength, MinCellChars, MaxCellChars),
    };

    /// <summary>The text shown for a NULL cell.</summary>
    public string NullLabel => NullText switch { NullDisplay.Parenthesized => "(null)", NullDisplay.Empty => "", _ => "NULL" };
}

/// <summary>Document stores: the cost guard of a full Scan and the reload of restored tabs.</summary>
public sealed record DataSettings
{
    public const int MinScanConfirmMegabytes = 0, MaxScanConfirmMegabytes = 1_000_000;

    /// <summary>A full Scan of a table bigger than this asks first; 0 asks for every non-empty table.</summary>
    public int ScanConfirmMegabytes { get; set; } = 100;

    /// <summary>Whether a restored Query tab reads again when opened; a restored Scan never does.</summary>
    public bool ReloadRestoredQueries { get; set; }

    public DataSettings Normalized() => this with
    {
        ScanConfirmMegabytes = Math.Clamp(ScanConfirmMegabytes, MinScanConfirmMegabytes, MaxScanConfirmMegabytes),
    };
}

/// <summary>
/// Shortcut overrides: command id to its gestures as text (<c>Ctrl+Shift+P</c>). A command absent from the map keeps its
/// default; a present command with an empty list is deliberately unbound.
/// </summary>
/// <remarks>
/// Equality is by content: a record compares a dictionary and its arrays by reference, and the settings service tells "changed"
/// from "same" with <c>==</c>, so saving an unchanged copy must not raise a change.
/// </remarks>
public sealed record KeyBindingSettings
{
    public Dictionary<string, string[]> Overrides { get; set; } = new();

    /// <summary>
    /// A new, safe copy for a hand-edited file: null dictionary or lists become empty, unknown command ids, malformed gestures
    /// and duplicates are dropped, gestures are rewritten in their canonical text. Empty lists stay (they mean "unbound").
    /// </summary>
    public KeyBindingSettings Normalized()
    {
        var overrides = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (id, texts) in Overrides ?? [])
        {
            if (id is null || !ShortcutCatalogue.IsKnown(id)) continue;

            var seen = new HashSet<Gesture>();
            var gestures = new List<string>();
            foreach (var text in texts ?? [])
                if (Gesture.TryParse(text, out var gesture) && seen.Add(gesture)) gestures.Add(gesture.ToString());
            overrides[id] = [.. gestures];
        }
        return new KeyBindingSettings { Overrides = overrides };
    }

    public bool Equals(KeyBindingSettings? other)
    {
        if (ReferenceEquals(this, other)) return true;
        if (other is null) return false;

        var mine = Overrides ?? [];
        var theirs = other.Overrides ?? [];
        if (mine.Count != theirs.Count) return false;
        foreach (var (id, gestures) in mine)
            if (!theirs.TryGetValue(id, out var otherGestures) || !(gestures ?? []).AsSpan().SequenceEqual(otherGestures ?? [])) return false;
        return true;
    }

    public override int GetHashCode()
    {
        // Summed per entry so the order of the dictionary does not matter; the order of a gesture list does.
        var hash = 0;
        foreach (var (id, gestures) in Overrides ?? [])
        {
            var entry = new HashCode();
            entry.Add(id, StringComparer.Ordinal);
            foreach (var gesture in gestures ?? []) entry.Add(gesture, StringComparer.Ordinal);
            hash += entry.ToHashCode();
        }
        return hash;
    }
}

/// <summary>
/// User settings of the Settings dialog. One section per page: another feature adds its own section property here (with a
/// default) and copies it in <see cref="Normalized"/>. Missing sections of an old config file load as the defaults.
/// </summary>
public sealed record AppSettings
{
    public AppearanceSettings Appearance { get; set; } = new();
    public EditorSettings Editor { get; set; } = new();
    public ResultsSettings Results { get; set; } = new();
    public DataSettings Data { get; set; } = new();
    public KeyBindingSettings KeyBindings { get; set; } = new();

    /// <summary>A copy that is safe to use: null sections (hand-edited file) become defaults and numbers are clamped.</summary>
    public AppSettings Normalized() => this with
    {
        Appearance = (Appearance ?? new()).Normalized(),
        Editor = (Editor ?? new()).Normalized(),
        Results = (Results ?? new()).Normalized(),
        Data = (Data ?? new()).Normalized(),
        KeyBindings = (KeyBindings ?? new()).Normalized(),
    };
}
