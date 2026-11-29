using DbExplorer.Core.Model;

namespace DbExplorer.App.Settings;

/// <summary>
/// Ctrl+wheel and Ctrl+= / Ctrl+- / Ctrl+0 in the SQL editor: they change the editor font size of the settings (the same
/// value as Settings > Editor > Font size, so every script tab follows and the size is kept), one pixel a step.
/// </summary>
public static class EditorZoom
{
    /// <summary>The size one step in (<paramref name="steps"/> &gt; 0) or out from <paramref name="current"/>, clamped.</summary>
    public static double Step(double current, int steps) =>
        Math.Clamp(Math.Round(current) + steps, EditorSettings.MinFontSize, EditorSettings.MaxFontSize);

    /// <summary>Changes the editor font size by <paramref name="steps"/> pixels; 0 resets it to the default size.</summary>
    public static void Apply(SettingsService settings, int steps)
    {
        var size = steps == 0 ? new EditorSettings().FontSize : Step(settings.Current.Editor.FontSize, steps);
        settings.Update(s => s with { Editor = s.Editor with { FontSize = size } });
    }
}
