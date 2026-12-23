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
        if (CreateActionTab(sheet, fromClaude: false) is not { } tab) return null;
        Tabs.Add(tab);
        ActiveTab = tab;
        var unknown = tab.Cards.Count(c => c.Connection is null);
        if (unknown > 0) Status.Info($"{unknown} of {tab.Cards.Count} actions have no connection here: their buttons are off.");
        return tab;
    }

    private ActionTabViewModel? CreateActionTab(ActionSheet sheet, bool fromClaude)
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
            Tree.RefreshSchemaQuietlyAsync);
        return new ActionTabViewModel(sheet, connection, hooks, fromClaude);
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
