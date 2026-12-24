using System.Collections.ObjectModel;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Sessions;

namespace DbExplorer.App.ViewModels;

/// <summary>What an action tab needs from the shell.</summary>
/// <param name="GetConfig">The saved connections, read again at each click.</param>
/// <param name="ResolveSession">The live session of a connection (connecting it through the tree), null when deleted.</param>
/// <param name="Guard">The confirmation of writes on production.</param>
/// <param name="Confirm">The confirmation of writes elsewhere.</param>
/// <param name="OpenInScript">Opens a script tab on a connection, named and filled with the SQL of the step of that id.</param>
/// <param name="Files">File pickers; without them a tab without a file cannot be saved outside the library.</param>
/// <param name="Dialogs">The "Save script" dialog and the Save / Discard / Cancel question of a close.</param>
/// <param name="FileUsed">Told the path of every file written (recent files, library refresh).</param>
public sealed record ActionTabHooks(
    Func<AppConfig> GetConfig,
    Func<Guid, CancellationToken, Task<Session?>> ResolveSession,
    ProductionGuard Guard,
    IDialogService Confirm,
    Action<ConnectionConfig, string, string, Guid> OpenInScript,
    StatusModel Status,
    QueryHistory? History = null,
    Func<Guid, CancellationToken, Task>? RefreshSchema = null,
    IScriptFiles? Files = null,
    IEditDialogs? Dialogs = null,
    ScriptLibrary? Library = null,
    Action<string>? FileUsed = null,
    ScriptSessionStore? Store = null);

/// <summary>How a tab of the last run comes back.</summary>
/// <param name="Id">Its identity, the key of its autosave.</param>
/// <param name="Bound">The connections its buttons were tied to; null to find them like in a file.</param>
/// <param name="Saved">What its file holds now; null when it has no file or it cannot be read.</param>
public sealed record ActionRestore(Guid Id, IReadOnlyList<Guid?>? Bound, ActionSheet? Saved);

/// <summary>
/// A tab of buttons, each running its SQL on its own connection. Nothing runs by itself. The tab's colour and badges are those
/// of the step with the highest environment.
/// </summary>
public sealed partial class ActionTabViewModel : TabViewModel
{
    private readonly ActionTabHooks _hooks;
    private string _sheetTitle;

    /// <param name="connection">Stands for the tab until <see cref="Refresh"/> picks the card with the highest environment.</param>
    public ActionTabViewModel(ActionSheet sheet, ConnectionConfig connection, ActionTabHooks hooks, bool fromClaude = false,
        string? filePath = null, ActionRestore? restore = null)
        : base(connection)
    {
        _filePath = filePath;
        _hooks = hooks;
        _sheetTitle = sheet.Title;
        _description = sheet.Description;
        _icon = sheet.Icon;
        _width = sheet.Width;
        FromClaude = fromClaude;
        Id = restore?.Id ?? Guid.NewGuid();
        var config = hooks.GetConfig();
        Cards = new(sheet.Actions.Select((a, i) =>
        {
            // A button that had a connection keeps that one, even deleted: a restart never moves it to a namesake.
            var bound = restore?.Bound?[i];
            var found = bound is null ? Resolve(config, a) : config.Connections.FirstOrDefault(c => c.Id == bound);
            return new ActionCardViewModel(a, found, hooks, bound);
        }));
        Refresh();
        WatchPresentation();
        WatchLayout(restore);
        FlushPersist();
    }

    public Guid Id { get; }

    public ObservableCollection<ActionCardViewModel> Cards { get; }

    /// <summary>Claude Code proposed the buttons: the tab says to read the SQL first.</summary>
    public bool FromClaude { get; private set; }

    /// <summary>The title of the sheet, without what the tab strip adds.</summary>
    internal string SheetTitle => _sheetTitle;

    private string Name => _sheetTitle.Length == 0 ? "Actions" : _sheetTitle;

    public override string Title => FilePath is { } path ? Path.GetFileName(path) : FromClaude ? "Claude: " + Name : Name;

    /// <summary>The line at the top of the tab.</summary>
    public string Heading => Name;

    public string Hint => FromClaude
        ? "Proposed by Claude Code. Check the SQL before you press Run."
        : "Nothing runs until you press Run.";

    public override string IconKey => ActionIconKeys.For(Icon) ?? "IconPlayAll";

    /// <summary>What a file holds: the actions, never their results.</summary>
    public ActionSheet ToSheet() =>
        new(_sheetTitle, Cards.Select(c => c.ToAction()).ToList()) { Description = Description, Icon = Icon, Width = Width };

    /// <summary>Stops every run (the tab is closing).</summary>
    public void CancelRuns()
    {
        foreach (var card in Cards) card.Close();
    }

    /// <summary>The connections were edited: the cards and the tab's colour follow.</summary>
    public void Refresh()
    {
        foreach (var card in Cards) card.Refresh();
        if (Cards.Select(c => c.Connection).OfType<ConnectionConfig>().MaxBy(c => c.Environment) is { } highest) Connection = highest;
        NotifyGroupsChanged();
        Arrange();
    }

    /// <summary>The saved connection of an action: by id, else by name when exactly one has it (files shared between machines).</summary>
    internal static ConnectionConfig? Resolve(AppConfig config, ActionCard action)
    {
        if (config.Connections.FirstOrDefault(c => c.Id == action.ConnectionId) is { } byId) return byId;
        var named = config.Connections.Where(c => string.Equals(c.Name, action.ConnectionName, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return named.Count == 1 ? named[0] : null;
    }
}
