namespace DbExplorer.App.Views;

/// <summary>
/// The width of the Claude panel beside a script tab, shared by every script tab: a drag on its splitter changes it and it
/// is saved with the window placement. Null: nothing chosen yet, the panel opens at <see cref="DefaultWidth"/>.
/// </summary>
public static class ClaudePanelLayout
{
    public const double DefaultWidth = 400;
    public const double MinWidth = 300;
    public const double MaxWidth = 2000;

    public static double? Width { get; set; }

    /// <summary>The width when it is a plausible one, otherwise null (also rejects NaN).</summary>
    public static double? Valid(double? width) => width is >= MinWidth and <= MaxWidth ? width : null;
}
