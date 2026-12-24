using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>Action tabs: buttons that run SQL.</summary>
public partial class MainViewModel
{
    /// <summary>
    /// Opens a tab of buttons and makes it active; nothing runs. Null, with the reason in the status bar, when none of its
    /// connections is known here.
    /// </summary>
    public ActionTabViewModel? OpenActionSheet(ActionSheet sheet, string? filePath)
    {
        if (CreateActionTab(sheet, fromClaude: false, filePath) is not { } tab) return null;
        Tabs.Add(tab);
        ActiveTab = tab;
        var unknown = tab.Cards.Count(c => c.Connection is null);
        if (unknown > 0) Status.Info($"{unknown} of {tab.Cards.Count} actions have no connection here: their buttons are off.");
        return tab;
    }

    /// <summary>Opens a <c>.dbxactions</c> file, or goes to its tab. A file that cannot be used opens nothing and says why.</summary>
    private async Task OpenActionFileAsync(string path)
    {
        if (ShowOpenActions(path)) return;
        ActionSheet sheet;
        try
        {
            sheet = await Task.Run(() => ReadActionFile(path));
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            Status.Error($"Cannot open {Path.GetFileName(path)}: {ErrorText.Describe(e)}");
            return;
        }
        if (!ShowOpenActions(path) && OpenActionSheet(sheet, path) is not null) OnScriptFileUsed(path);
    }

    private bool ShowOpenActions(string path)
    {
        var open = Tabs.OfType<ActionTabViewModel>()
            .FirstOrDefault(t => t.FilePath is { } p && string.Equals(Path.GetFullPath(p), path, StringComparison.OrdinalIgnoreCase));
        if (open is not null) ActiveTab = open;
        return open is not null;
    }

    private static ActionSheet ReadActionFile(string path)
    {
        // Checked before reading: the file may be anything.
        if (new FileInfo(path).Length > ActionSheetFile.MaxFileBytes) throw new FormatException("The action file is too large.");
        return ActionSheetFile.Parse(File.ReadAllText(path));
    }

    // Autosaves of action tabs, in a folder of their own: an older build would open a copy left among the scripts as one.
    private ScriptSessionStore? _actionStore;

    private Dictionary<Guid, SavedScript> LoadActionCopies()
    {
        try
        {
            return _actionStore?.LoadAll().GroupBy(c => c.TabId).ToDictionary(g => g.Key, g => g.First()) ?? [];
        }
        catch (Exception e)
        {
            Status.Error($"Cannot read the unsaved actions: {ErrorText.Describe(e)}");
            return [];
        }
    }

    /// <summary>
    /// The action tab of the last run: from its autosave when there is one (unsaved work), else from its file. Null after
    /// adding the reason to <paramref name="problems"/>.
    /// </summary>
    private ActionTabViewModel? RestoreActionTab(
        Guid? id, string? path, Dictionary<Guid, SavedScript> copies, List<string> problems)
    {
        if (path is not null) path = Relocate(path);
        var name = path is null ? "An unsaved action tab" : Path.GetFileName(path);
        if (id is { } key && _actionStore is { } store)
        {
            if (copies.TryGetValue(key, out var copy))
            {
                try
                {
                    var saved = ActionAutosave.Parse(copy.Text!);
                    var file = path ?? (copy.FilePath is { } kept ? Relocate(kept) : null);
                    if (file is not null && !ActionSheetFile.IsActionFile(file)) file = null;
                    return CreateActionTab(saved.Sheet, saved.FromClaude, file,
                        new ActionRestore(key, saved.Bound, file is null ? null : TryReadActionFile(file)));
                }
                catch (FormatException e)
                {
                    problems.Add($"{name}: the unsaved copy could not be read ({e.Message}); it is kept in {store.Folder}.");
                    id = null;   // the file, under another identity: the copy is not to be deleted
                }
            }
            else if (store.Exists(key))
            {
                problems.Add($"{name}: the unsaved copy could not be read; it is kept in {store.Folder}.");
                id = null;
            }
        }
        if (path is null)
        {
            if (id is not null) problems.Add("An unsaved action tab was not restored: its copy is gone.");
            return null;
        }
        try
        {
            var sheet = ReadActionFile(path);
            return CreateActionTab(sheet, fromClaude: false, path, new ActionRestore(id ?? Guid.NewGuid(), null, sheet));
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            problems.Add($"{name} was not restored: {ErrorText.Describe(e)}");
        }
        return null;
    }

    private static ActionSheet? TryReadActionFile(string path)
    {
        try
        {
            return ReadActionFile(path);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private ActionTabViewModel? CreateActionTab(
        ActionSheet sheet, bool fromClaude, string? filePath = null, ActionRestore? restore = null)
    {
        var connection = sheet.Actions.Select(a => ActionTabViewModel.Resolve(Tree.Config, a)).FirstOrDefault(c => c is not null);
        if (connection is null)
        {
            // A restored tab is kept with its buttons off: dropping it would lose it.
            if (restore is null)
            {
                var names = string.Join(", ", sheet.Actions.Select(a => a.ConnectionName).Distinct().Take(5));
                Status.Error($"Cannot open the actions: none of their connections is known here ({names}).");
                return null;
            }
            var first = sheet.Actions[0];
            connection = new ConnectionConfig(first.ConnectionId, first.ConnectionName, DbKind.Sqlite,
                null, null, null, "", null, null, false, false, false);
        }

        ActionTabViewModel? tab = null;
        var hooks = new ActionTabHooks(
            () => Tree.Config, ResolveScriptSessionAsync, Guard, Tree.Dialogs,
            (c, label, sql, step) => OpenActionInScript(c, label, sql, tab!.LinkStep(step)), Status, _history,
            Tree.RefreshSchemaQuietlyAsync, _scriptFiles, _scriptDialogs, _testSets, OnScriptFileUsed, _actionStore);
        return tab = new ActionTabViewModel(sheet, connection, hooks, fromClaude, filePath, restore);
    }

    private void OpenActionInScript(ConnectionConfig connection, string label, string sql, StepLink step)
    {
        var tab = CreateScriptTab(connection, null);
        tab.ShowStep(label, sql, step);
        Tabs.Add(tab);
        ActiveTab = tab;
    }
}
