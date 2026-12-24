using CommunityToolkit.Mvvm.ComponentModel;

namespace DbExplorer.App.ViewModels;

/// <summary>A library section of the navigator (folders and files). Always present while the section is shown.</summary>
public abstract partial class LibrarySectionNodeViewModel : TreeNodeViewModel
{
    /// <summary>Full path of the library folder (drops and "new here" commands land in it).</summary>
    public string Path { get; set; } = "";

    /// <summary>Owner whose commands the context menu binds to.</summary>
    public ConnectionTreeViewModel? Tree { get; set; }

    /// <summary>True while the library holds nothing: the section then says how to start.</summary>
    [ObservableProperty] private bool _isLibraryEmpty;
}

/// <summary>The saved .sql scripts.</summary>
public sealed class ScriptsSectionNodeViewModel : LibrarySectionNodeViewModel
{
    public override string Title => "Scripts";
}

/// <summary>The saved action tabs.</summary>
public sealed class TestSetsSectionNodeViewModel : LibrarySectionNodeViewModel
{
    public override string Title => "Test sets";
}

/// <summary>A folder of a library (a real directory). Its children are listed when it is first expanded.</summary>
public sealed class ScriptFolderNodeViewModel(string path) : TreeNodeViewModel
{
    /// <summary>Full path of the directory.</summary>
    public string Path { get; } = path;

    public override string Title => System.IO.Path.GetFileName(Path);

    public ConnectionTreeViewModel? Tree { get; set; }

    /// <summary>"New script" makes sense here: false in the test sets.</summary>
    public bool HoldsScripts { get; init; } = true;
}

/// <summary>A file of a library (a .sql script or a .dbxactions test set). The title is the file name without its extension.</summary>
public sealed class ScriptFileNodeViewModel(string path) : TreeNodeViewModel
{
    /// <summary>Full path of the file.</summary>
    public string Path { get; } = path;

    public override string Title => System.IO.Path.GetFileNameWithoutExtension(Path);

    public bool IsActions => Core.Scripting.ActionSheetFile.IsActionFile(Path);

    public string IconKey => IsActions ? "IconPlayAll" : "IconScript";

    /// <summary>The path, shown as the row tooltip.</summary>
    public string Tooltip => Path;

    public ConnectionTreeViewModel? Tree { get; set; }
}
