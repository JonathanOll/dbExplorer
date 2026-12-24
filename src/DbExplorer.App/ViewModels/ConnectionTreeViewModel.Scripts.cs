using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>The library sections of the navigator, "Scripts" and "Test sets": real folders and files.</summary>
public partial class ConnectionTreeViewModel
{
    private LibrarySection? _scripts, _testSets;

    private IEnumerable<LibrarySection> Sections => new[] { _scripts, _testSets }.OfType<LibrarySection>();

    /// <summary>The section a path belongs to, or null.</summary>
    private LibrarySection? SectionOf(string path) => Sections.FirstOrDefault(s => s.Library.Contains(path));

    /// <summary>The script library behind the Scripts section; null (tests, no data folder) leaves the section out.</summary>
    public ScriptLibrary? Library => _scripts?.Library;

    /// <summary>Opens a library script in a tab (wired to <see cref="MainViewModel"/>); activates the tab when the file is already open.</summary>
    public Func<string, Task>? ScriptFileOpener { get; set; }

    /// <summary>Puts text on the clipboard (wired by the window layer).</summary>
    public Func<string, Task>? CopyText { get; set; }

    /// <summary>Selects a file in the system file manager (wired by the window layer).</summary>
    public Action<string>? RevealInShell { get; set; }

    /// <summary>Opens a folder in the system file manager (wired by the window layer).</summary>
    public Action<string>? OpenFolderInShell { get; set; }

    /// <summary>
    /// Raised after a script or folder was renamed or moved (old path, new path) or deleted (old path, null) so open tabs can
    /// follow their file.
    /// </summary>
    public event Action<string, string?>? ScriptPathChanged;

    /// <summary>Gives the tree its script library and shows the Scripts section (only the directory listing is read).</summary>
    public void UseLibrary(ScriptLibrary library)
    {
        _scripts = new LibrarySection(library, new ScriptsSectionNodeViewModel { Tree = this, IsExpanded = true }, "script", () => Config.ShowScripts);
        Rebuild();
    }

    /// <summary>Shows the Test sets section, under the scripts.</summary>
    public void UseTestSets(ScriptLibrary library)
    {
        _testSets = new LibrarySection(library, new TestSetsSectionNodeViewModel { Tree = this, IsExpanded = true }, "test set", () => Config.ShowTestSets);
        Rebuild();
    }

    /// <summary>View menu: the Scripts section is shown.</summary>
    public bool ShowScripts => Config.ShowScripts;

    public bool ShowTestSets => Config.ShowTestSets;

    [RelayCommand]
    private void ToggleScripts()
    {
        Config.ShowScripts = !Config.ShowScripts;
        SaveSetting();
        OnPropertyChanged(nameof(ShowScripts));
        Rebuild();
    }

    [RelayCommand]
    private void ToggleTestSets()
    {
        Config.ShowTestSets = !Config.ShowTestSets;
        SaveSetting();
        OnPropertyChanged(nameof(ShowTestSets));
        Rebuild();
    }

    /// <summary>Adds the sections to the node list (called by <see cref="Rebuild"/>, last: they are the least connection-like part).</summary>
    private void AddLibrarySections()
    {
        foreach (var section in Sections.Where(s => s.Shown()))
        {
            section.Node.Path = section.Library.Root;
            Fill(section);
            Nodes.Add(section.Node);
        }
    }

    private void Fill(LibrarySection section)
    {
        var entries = ListSafely(section, section.Library.Root);
        section.Node.Children = new ObservableCollection<TreeNodeViewModel>(EntryNodes(section, entries));
        section.Node.IsLibraryEmpty = entries.Count == 0;
    }

    private IReadOnlyList<LibraryEntry> ListSafely(LibrarySection section, string folder)
    {
        try
        {
            return section.Library.List(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ScriptLibraryException)
        {
            _status.Error($"Cannot read the {section.Noun} folder {folder}: {ErrorText.Describe(e)}");
            return [];
        }
    }

    /// <summary>Nodes of one level. A folder lists its content when first expanded; one that was expanded before stays expanded.</summary>
    private IEnumerable<TreeNodeViewModel> EntryNodes(LibrarySection section, IReadOnlyList<LibraryEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (!entry.IsFolder)
            {
                yield return new ScriptFileNodeViewModel(entry.Path) { Tree = this };
                continue;
            }
            var path = entry.Path;
            var folder = new ScriptFolderNodeViewModel(path)
            {
                Tree = this, IsExpanded = section.Expanded.Contains(path), HoldsScripts = section == _scripts,
            };
            folder.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != nameof(TreeNodeViewModel.IsExpanded)) return;
                if (folder.IsExpanded) section.Expanded.Add(path); else section.Expanded.Remove(path);
            };
            folder.SetLazyChildren(() => [.. EntryNodes(section, ListSafely(section, path))]);
            yield return folder;
        }
    }

    /// <summary>Re-reads the libraries into their sections (expanded folders stay expanded).</summary>
    [RelayCommand]
    public void RefreshScripts()
    {
        var shown = Sections.Where(s => s.Shown()).ToList();
        if (shown.Count == 0) return;
        var selected = (SelectedNode as ScriptFileNodeViewModel)?.Path ?? (SelectedNode as ScriptFolderNodeViewModel)?.Path;
        foreach (var section in shown) Fill(section);
        ApplyFilter();
        if (selected is not null && FindScriptNode(selected) is { } again) SelectedNode = again;
    }

    /// <summary>The realized node of a library path (a collapsed folder's children do not exist yet), or null.</summary>
    public TreeNodeViewModel? FindScriptNode(string path)
    {
        return SectionOf(path) is { } section ? Find(section.Node) : null;

        TreeNodeViewModel? Find(TreeNodeViewModel parent)
        {
            foreach (var child in parent.Children)
            {
                var childPath = (child as ScriptFileNodeViewModel)?.Path ?? (child as ScriptFolderNodeViewModel)?.Path;
                if (string.Equals(childPath, path, StringComparison.OrdinalIgnoreCase)) return child;
                if (child is ScriptFolderNodeViewModel && Find(child) is { } deeper) return deeper;
            }
            return null;
        }
    }

    // ---- commands ----

    private static string? PathOf(TreeNodeViewModel? node) => node switch
    {
        ScriptFileNodeViewModel f => f.Path,
        ScriptFolderNodeViewModel d => d.Path,
        LibrarySectionNodeViewModel s => s.Path,
        _ => null,
    };

    /// <summary>The folder a "new here" command works in: the folder itself, the folder of a file, the section root otherwise.</summary>
    private string? TargetFolderOf(TreeNodeViewModel? node) => node switch
    {
        ScriptFolderNodeViewModel d => d.Path,
        ScriptFileNodeViewModel f => System.IO.Path.GetDirectoryName(f.Path),
        LibrarySectionNodeViewModel s => s.Path,
        _ => Library?.Root,
    };

    /// <summary>Runs a library operation: a refusal or an IO problem goes to the status bar, never out as an exception.</summary>
    private bool Try(Func<string> operation, string what, out string result)
    {
        result = "";
        try
        {
            result = operation();
            return true;
        }
        catch (ScriptLibraryException e)
        {
            _status.Error(e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _status.Error($"Cannot {what}: {ErrorText.Describe(e)}");
        }
        return false;
    }

    /// <summary>Double-click / Enter on a script: opens it (or goes to its tab).</summary>
    [RelayCommand]
    public async Task OpenScriptAsync(ScriptFileNodeViewModel? node)
    {
        if (node is null) return;
        if (ScriptFileOpener is null)
        {
            _status.Info("Opening scripts is not available.");
            return;
        }
        try
        {
            await ScriptFileOpener(node.Path);
        }
        catch (Exception e)
        {
            _status.Error($"Cannot open {node.Path}: {ErrorText.Describe(e)}");
        }
    }

    [RelayCommand]
    public async Task NewScriptHereAsync(TreeNodeViewModel? node)
    {
        if (Library is null || TargetFolderOf(node) is not { } folder || !Library.Contains(folder)) return;
        var name = await _dialogs.PromptTextAsync(new PromptRequest("New script", $"Name of the new script in {Describe(folder)}", "New script", "Create",
            n => ScriptLibrary.ValidateName(n)));
        if (name is null) return;
        if (!Try(() => Library.SaveNew(folder, name.Trim(), ""), "create the script", out var path)) return;
        ExpandToShow(folder);
        RefreshScripts();
        if (FindScriptNode(path) is { } created) SelectedNode = created;
        if (ScriptFileOpener is { } open)
        {
            try { await open(path); }
            catch (Exception e) { _status.Error($"Cannot open {path}: {ErrorText.Describe(e)}"); }
        }
    }

    [RelayCommand]
    public async Task NewScriptFolderAsync(TreeNodeViewModel? node)
    {
        if (TargetFolderOf(node) is not { } parent || SectionOf(parent) is not { Library: var library }) return;
        var name = await _dialogs.PromptTextAsync(new PromptRequest("New folder", $"Name of the new folder in {Describe(parent)}", "", "Create",
            n => ScriptLibrary.ValidateName(n)));
        if (name is null) return;
        if (!Try(() => library.CreateFolder(parent, name.Trim()), "create the folder", out var path)) return;
        ExpandToShow(parent);
        RefreshScripts();
        if (FindScriptNode(path) is { } created) SelectedNode = created;
        _status.Success($"Created folder {name.Trim()}.");
    }

    [RelayCommand]
    public async Task RenameScriptNodeAsync(TreeNodeViewModel? node)
    {
        if (node is not (ScriptFileNodeViewModel or ScriptFolderNodeViewModel) || PathOf(node) is not { } path
            || SectionOf(path) is not { } section) return;
        var isFolder = node is ScriptFolderNodeViewModel;
        var name = await _dialogs.PromptTextAsync(new PromptRequest(isFolder ? "Rename folder" : $"Rename {section.Noun}", "New name", node.Title, "Rename",
            n => ScriptLibrary.ValidateName(n)));
        if (name is null || name.Trim() == node.Title) return;
        if (!Try(() => section.Library.Rename(path, name.Trim()), "rename", out var renamed)) return;
        MovedExpansion(section, path, renamed);
        RefreshScripts();
        if (FindScriptNode(renamed) is { } again) SelectedNode = again;
        ScriptPathChanged?.Invoke(path, renamed);
    }

    [RelayCommand]
    public async Task DeleteScriptNodeAsync(TreeNodeViewModel? node)
    {
        if (node is not (ScriptFileNodeViewModel or ScriptFolderNodeViewModel) || PathOf(node) is not { } path
            || SectionOf(path) is not { } section) return;
        ConfirmRequest request;
        if (node is ScriptFolderNodeViewModel folder)
        {
            int count;
            try { count = section.Library.CountScripts(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ScriptLibraryException) { count = 0; }
            request = new ConfirmRequest("Delete folder", $"Delete the folder \"{folder.Title}\"" + (count > 0 ? $" and the {count} {section.Noun}{(count == 1 ? "" : "s")} in it?" : "?"),
                "Delete", "The files are deleted for good: they do not go to the recycle bin.", DialogTone.Danger);
        }
        else
        {
            request = new ConfirmRequest($"Delete {section.Noun}", $"Delete the {section.Noun} \"{node.Title}\"?", "Delete",
                "The file is deleted for good: it does not go to the recycle bin.", DialogTone.Danger);
        }
        if (!await _dialogs.ConfirmAsync(request)) return;
        if (!Try(() => { section.Library.Delete(path, recursive: true); return path; }, "delete", out _)) return;
        section.Expanded.RemoveWhere(p => p.StartsWith(path, StringComparison.OrdinalIgnoreCase));
        RefreshScripts();
        _status.Info($"Deleted {node.Title}.");
        ScriptPathChanged?.Invoke(path, null);
    }

    [RelayCommand]
    public void DuplicateScript(ScriptFileNodeViewModel? node)
    {
        if (node is null || SectionOf(node.Path) is not { Library: var library, Noun: var noun }) return;
        if (!Try(() => library.Duplicate(node.Path), $"duplicate the {noun}", out var copy)) return;
        RefreshScripts();
        if (FindScriptNode(copy) is { } created) SelectedNode = created;
        _status.Success($"Duplicated as {System.IO.Path.GetFileName(copy)}.");
    }

    /// <summary>"Move to folder…": asks for the target in a list of the library folders.</summary>
    [RelayCommand]
    public async Task MoveScriptNodeAsync(TreeNodeViewModel? node)
    {
        if (node is not (ScriptFileNodeViewModel or ScriptFolderNodeViewModel) || PathOf(node) is not { } path
            || SectionOf(path) is not { } section) return;
        List<string?> targets = [];
        List<string> labels = [];
        var parent = System.IO.Path.GetDirectoryName(path);
        void Offer(string? target, string label)
        {
            if (string.Equals(target ?? section.Library.Root, parent, StringComparison.OrdinalIgnoreCase)) return;   // already there
            if (node is ScriptFolderNodeViewModel && target is not null
                && (string.Equals(target, path, StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith(path + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))) return;   // into itself
            targets.Add(target);
            labels.Add(label);
        }
        Offer(null, $"{section.Name} (top level)");
        foreach (var f in section.Library.AllFolders()) Offer(f.Path, f.RelativeName);
        if (targets.Count == 0)
        {
            _status.Info("There is no other folder to move it to. Create one first.");
            return;
        }
        var choice = await _dialogs.ChooseAsync("Move to folder", $"Move \"{node.Title}\" to:", labels);
        if (choice is not { } index || index < 0 || index >= targets.Count) return;
        MoveScriptNode(path, targets[index]);
    }

    /// <summary>Whether a drop of <paramref name="path"/> on <paramref name="targetFolder"/> stays in its own library.</summary>
    public bool CanMoveScript(string path, string targetFolder) => SectionOf(path) is { } section && section.Library.Contains(targetFolder);

    /// <summary>
    /// Moves a file or folder into a folder of its library (null = the top level). Used by the menu and by a drop; refusals
    /// (another library included) go to the status bar.
    /// </summary>
    public bool MoveScriptNode(string path, string? targetFolder)
    {
        if (SectionOf(path) is not { } section) return false;
        if (!Try(() => section.Library.Move(path, targetFolder), "move", out var moved)) return false;
        if (string.Equals(moved, path, StringComparison.OrdinalIgnoreCase)) return true;   // dropped where it already was
        MovedExpansion(section, path, moved);
        if (targetFolder is not null) ExpandToShow(targetFolder);
        RefreshScripts();
        if (FindScriptNode(moved) is { } again) SelectedNode = again;
        _status.Info($"Moved {System.IO.Path.GetFileNameWithoutExtension(moved)} to {Describe(targetFolder ?? section.Library.Root)}.");
        ScriptPathChanged?.Invoke(path, moved);
        return true;
    }

    [RelayCommand]
    public async Task CopyScriptPathAsync(TreeNodeViewModel? node)
    {
        if (PathOf(node) is not { } path || CopyText is null) return;
        try
        {
            await CopyText(path);
            _status.Info($"Copied {path}.");
        }
        catch (Exception e)
        {
            _status.Error($"Cannot copy to the clipboard: {ErrorText.Describe(e)}");
        }
    }

    [RelayCommand]
    public void ShowScriptInExplorer(TreeNodeViewModel? node)
    {
        if (PathOf(node) is not { } path) return;
        if (node is LibrarySectionNodeViewModel) OpenSectionFolder(node);
        else if (node is ScriptFolderNodeViewModel) OpenFolder(path);
        else RevealInShell?.Invoke(path);
    }

    /// <summary>Opens the script library folder in the file manager (created first when it does not exist yet).</summary>
    [RelayCommand]
    public void OpenLibraryFolder()
    {
        if (_scripts is { } scripts) OpenRoot(scripts);
    }

    /// <summary>The same for the section whose header was asked.</summary>
    [RelayCommand]
    private void OpenSectionFolder(TreeNodeViewModel? node)
    {
        if (Sections.FirstOrDefault(s => s.Node == node) is { } section) OpenRoot(section);
    }

    private void OpenRoot(LibrarySection section)
    {
        if (!Try(() => { section.Library.EnsureRoot(); return section.Library.Root; }, $"create the {section.Noun} folder", out var root)) return;
        OpenFolder(root);
    }

    private void OpenFolder(string path)
    {
        try { OpenFolderInShell?.Invoke(path); }
        catch (Exception e) { _status.Error($"Cannot open {path}: {ErrorText.Describe(e)}"); }
    }

    // ---- helpers ----

    private string Describe(string folder) =>
        Sections.FirstOrDefault(s => string.Equals(folder, s.Library.Root, StringComparison.OrdinalIgnoreCase)) is { } section
            ? $"the {section.Name} folder" : $"\"{System.IO.Path.GetFileName(folder)}\"";

    /// <summary>Remembers that <paramref name="folder"/> (and its ancestors) is open so the next refresh shows what was just created in it.</summary>
    private void ExpandToShow(string folder)
    {
        if (SectionOf(folder) is not { } section) return;
        for (var dir = folder; dir is not null && !string.Equals(dir, section.Library.Root, StringComparison.OrdinalIgnoreCase); dir = System.IO.Path.GetDirectoryName(dir))
        {
            section.Expanded.Add(dir);
            if (FindScriptNode(dir) is ScriptFolderNodeViewModel node) node.IsExpanded = true;
        }
    }

    /// <summary>A folder that moved keeps its expansion (and its sub-folders').</summary>
    private static void MovedExpansion(LibrarySection section, string from, string to)
    {
        var moved = section.Expanded.Where(p => p.StartsWith(from, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var old in moved)
        {
            section.Expanded.Remove(old);
            section.Expanded.Add(to + old[from.Length..]);
        }
    }
}
