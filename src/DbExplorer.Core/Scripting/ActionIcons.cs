namespace DbExplorer.Core.Scripting;

/// <summary>
/// The icons a step of an action tab (or the tab itself) can ask for, by friendly name: what the files and the Claude tools
/// accept. The app draws each with one of its monochrome vectors.
/// </summary>
public static class ActionIcons
{
    public static readonly IReadOnlyList<string> Names =
    [
        "add", "delete", "check", "search", "edit", "refresh", "reset", "database", "table", "user", "mail", "money", "flag",
        "clock", "lock", "key", "link", "import", "export", "settings", "info", "warning",
    ];

    public static bool IsKnown(string? name) => name is not null && Names.Contains(name);
}
