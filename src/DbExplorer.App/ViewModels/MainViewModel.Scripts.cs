using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>One line of the File > Recent scripts menu.</summary>
/// <param name="Path">Full path of the script file (the tooltip).</param>
public sealed record RecentScriptItem(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>The folder, as a second line of context.</summary>
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>The script library and the recent scripts: opening, the File menu entries and keeping open tabs in step with the files.</summary>
public partial class MainViewModel
{
    private ScriptLibrary? _library;
    private ScriptLibrary? _testSets;
    private RecentScripts? _recent;

    /// <summary>The recent scripts the File menu shows; refreshed by <see cref="RefreshRecentScripts"/> when the submenu opens.</summary>
    public ObservableCollection<RecentScriptItem> RecentItems { get; } = [];

    public bool HasRecent => RecentItems.Count > 0;

    /// <summary>
    /// Gives the shell its script library (the Scripts section of the navigator, the "Save script" dialog) and the recent list.
    /// Only stores them: the directory is listed by the tree, the recent file is read when the menu first opens.
    /// </summary>
    public void UseScriptLibrary(ScriptLibrary library, RecentScripts recent)
    {
        _library = library;
        _recent = recent;
        Tree.ScriptFileOpener = OpenScriptPathAsync;
        Tree.ScriptPathChanged += OnLibraryPathChanged;
        Tree.UseLibrary(library);
    }

    /// <summary>
    /// Gives the shell the library of the saved action tabs (the Test sets section). Call after
    /// <see cref="UseScriptLibrary"/> and before the tabs are restored: action files still among the scripts move to it.
    /// </summary>
    public void UseTestSets(ScriptLibrary testSets)
    {
        _testSets = testSets;
        if (_library is { } scripts)
        {
            var (moved, problems) = TestSetMigration.Run(scripts.Root, testSets.Root);
            if (moved > 0)
            {
                _recent?.Relocate(Relocate);
                Status.Info(moved == 1 ? "1 action file moved from Scripts to Test sets." : $"{moved} action files moved from Scripts to Test sets.");
            }
            if (problems.Count > 0) Status.Error(string.Join(" ", problems));
        }
        Tree.UseTestSets(testSets);
    }

    // A path remembered from before the test sets had their own folder.
    private string Relocate(string path) =>
        _library is { } scripts && _testSets is { } testSets ? TestSetMigration.Relocate(path, scripts.Root, testSets.Root) : path;

    /// <summary>Re-reads the recent list into <see cref="RecentItems"/> (files that are gone are dropped).</summary>
    public void RefreshRecentScripts()
    {
        RecentItems.Clear();
        if (_recent is null) return;
        foreach (var path in _recent.Items) RecentItems.Add(new RecentScriptItem(path));
        OnPropertyChanged(nameof(HasRecent));
    }

    /// <summary>A script file was opened or saved: remember it, and show it in its section when it lives in a library.</summary>
    private void OnScriptFileUsed(string path)
    {
        _recent?.Add(path);
        if (_library?.Contains(path) == true || _testSets?.Contains(path) == true) Tree.RefreshScripts();
    }

    [RelayCommand]
    private async Task OpenRecentScriptAsync(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        path = Relocate(path);
        if (!File.Exists(path))
        {
            _recent?.Remove(path);
            Status.Error($"{path} no longer exists: it was removed from the recent scripts.");
            return;
        }
        await OpenScriptPathAsync(path);
    }

    [RelayCommand]
    private void ClearRecentScripts()
    {
        _recent?.Clear();
        RefreshRecentScripts();
        Status.Info("Recent scripts cleared.");
    }

    [RelayCommand]
    private void OpenLibraryFolder() => Tree.OpenLibraryFolderCommand.Execute(null);

    /// <summary>The File menu's Save acts on scripts and action tabs.</summary>
    public bool CanSaveActive => ActiveTab is ScriptTabViewModel or ActionTabViewModel;

    public string SaveMenuHeader => ActiveTab is ActionTabViewModel ? "_Save actions" : "_Save script";

    public string SaveAsMenuHeader => ActiveTab is ActionTabViewModel ? "Save actions _as…" : "Save script _as…";

    /// <summary>Tooltip of File, Save: why it is disabled.</summary>
    public string? SaveMenuTip => CanSaveActive ? null : NoScriptTab;

    [RelayCommand]
    private Task SaveActiveAsync() => ActiveTab switch
    {
        ScriptTabViewModel script => script.SaveAsync(),
        ActionTabViewModel actions => actions.SaveAsync(),
        _ => Task.CompletedTask,
    };

    /// <summary>File > Save script as…: always the file picker.</summary>
    [RelayCommand]
    private Task SaveScriptAsAsync() => ActiveTab switch
    {
        ScriptTabViewModel script => script.SaveAsAsync(),
        ActionTabViewModel actions => actions.SaveAsAsync(),
        _ => Task.CompletedTask,
    };

    /// <summary>
    /// Opens a script file on the active (or selected) connection: goes to its tab when it is already open, else reuses the empty
    /// script tab in front, else opens a new tab. Failures end up in the status bar.
    /// </summary>
    public async Task OpenScriptPathAsync(string path)
    {
        try
        {
            var full = Relocate(Path.GetFullPath(path));
            if (ActionSheetFile.IsActionFile(full))
            {
                await OpenActionFileAsync(full);
                return;
            }
            var open = Tabs.OfType<ScriptTabViewModel>()
                .FirstOrDefault(t => t.FilePath is { } p && string.Equals(Path.GetFullPath(p), full, StringComparison.OrdinalIgnoreCase));
            if (open is not null)
            {
                ActiveTab = open;
                return;
            }
            if ((ScriptTarget() ?? LibraryScriptTarget()) is not { } connection)
            {
                Status.Info("Select a connection in the tree or open a tab first, then open the script.");
                return;
            }
            if (RefusesScripts(connection)) return;

            var tab = ActiveTab is ScriptTabViewModel { FilePath: null } empty && string.IsNullOrWhiteSpace(empty.Text) ? empty : null;
            if (tab is null)
            {
                tab = CreateScriptTab(connection, null);
                Tabs.Add(tab);
            }
            ActiveTab = tab;
            await tab.OpenAsync(full);
        }
        catch (Exception e)
        {
            Status.Error($"Cannot open the script: {ErrorText.Describe(e)}");
        }
    }

    /// <summary>
    /// The connection a library script opens on when nothing selects one (a script node of the tree is not a connection): the
    /// last one selected, else the only one there is.
    /// </summary>
    private ConnectionConfig? LibraryScriptTarget()
    {
        var connections = Tree.Config.Connections;
        if (Tree.LastSelectedConnection is { } last && connections.FirstOrDefault(c => c.Id == last.Id) is { } current) return current;
        return connections.Count == 1 ? connections[0] : null;
    }

    /// <summary>A script or folder of the library was renamed, moved (new path) or deleted (null): the tabs on it follow.</summary>
    private void OnLibraryPathChanged(string oldPath, string? newPath)
    {
        foreach (var tab in Tabs)
            switch (tab)
            {
                case ScriptTabViewModel { FilePath: { } file } script:
                    if (Moved(file) is (true, var to)) script.FollowFile(to);
                    break;
                case ActionTabViewModel { FilePath: { } file } actions:
                    if (Moved(file) is (true, var target)) actions.FollowFile(target);
                    break;
            }

        (bool Follows, string? To) Moved(string file) =>
            string.Equals(file, oldPath, StringComparison.OrdinalIgnoreCase) ? (true, newPath)
            : file.StartsWith(oldPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                ? (true, newPath is null ? null : newPath + file[oldPath.Length..])
                : (false, null);
    }
}
