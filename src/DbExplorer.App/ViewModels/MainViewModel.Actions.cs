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

    /// <summary>The tab of a saved session entry, or null after adding the reason to <paramref name="problems"/>.</summary>
    private ActionTabViewModel? RestoreActionTab(string path, List<string> problems)
    {
        try
        {
            if (CreateActionTab(ReadActionFile(path), fromClaude: false, path) is { } tab) return tab;
            problems.Add($"{Path.GetFileName(path)} was not restored: none of its connections is known here.");
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            problems.Add($"{Path.GetFileName(path)} was not restored: {ErrorText.Describe(e)}");
        }
        return null;
    }

    private ActionTabViewModel? CreateActionTab(ActionSheet sheet, bool fromClaude, string? filePath = null)
    {
        var connection = sheet.Actions.Select(a => ActionTabViewModel.Resolve(Tree.Config, a)).FirstOrDefault(c => c is not null);
        if (connection is null)
        {
            var names = string.Join(", ", sheet.Actions.Select(a => a.ConnectionName).Distinct().Take(5));
            Status.Error($"Cannot open the actions: none of their connections is known here ({names}).");
            return null;
        }

        var hooks = new ActionTabHooks(
            () => Tree.Config, ResolveScriptSessionAsync, Guard, Tree.Dialogs, OpenActionInScript, Status, _history,
            Tree.RefreshSchemaQuietlyAsync, _scriptFiles, _scriptDialogs, _library, OnScriptFileUsed);
        return new ActionTabViewModel(sheet, connection, hooks, fromClaude, filePath);
    }

    private void OpenActionInScript(ConnectionConfig connection, string label, string sql)
    {
        var tab = CreateScriptTab(connection, null);
        tab.NameProposal(label);
        tab.Text = sql;
        Tabs.Add(tab);
        ActiveTab = tab;
    }
}
