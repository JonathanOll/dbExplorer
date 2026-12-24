using Avalonia.Controls;
using Avalonia.Platform.Storage;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App;

/// <summary>Real <see cref="IScriptFiles"/>: the platform file pickers of the main window.</summary>
public sealed class ScriptFiles(Window owner) : IScriptFiles
{
    private static readonly FilePickerFileType SqlFiles = new("SQL scripts") { Patterns = ["*.sql"] };
    private static readonly FilePickerFileType ActionFiles = new("Action tabs") { Patterns = ["*.dbxactions"] };
    private static readonly FilePickerFileType OpenFiles = new("Scripts and action tabs") { Patterns = ["*.sql", "*.dbxactions"] };
    private static readonly FilePickerFileType AllFiles = new("All files") { Patterns = ["*"] };

    public async Task<string?> PickSaveAsync(string suggestedName)
    {
        var actions = ActionSheetFile.IsActionFile(suggestedName);
        var file = await owner.Front().StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = actions ? "Save action tab" : "Save script",
            SuggestedFileName = suggestedName,
            DefaultExtension = actions ? "dbxactions" : "sql",
            FileTypeChoices = actions ? [ActionFiles] : [SqlFiles, AllFiles],
            ShowOverwritePrompt = true,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickOpenAsync()
    {
        var files = await owner.Front().StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open script",
            AllowMultiple = false,
            FileTypeFilter = [OpenFiles, AllFiles],
        });
        return files.Count == 0 ? null : files[0].TryGetLocalPath();
    }
}
