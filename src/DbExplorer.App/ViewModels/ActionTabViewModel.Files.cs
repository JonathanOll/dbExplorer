using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// The file of an action tab. A tab is unsaved until it has a file, then only when it differs from the file:
/// its layout (order, sizes, folded SQL), a step rewritten from a script tab, or what Claude changed in it.
/// </summary>
public sealed partial class ActionTabViewModel
{
    /// <summary>The <c>.dbxactions</c> file the tab was opened from or saved to; null when it has none.</summary>
    [ObservableProperty] private string? _filePath;

    partial void OnFilePathChanged(string? value)
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(HasUnsavedWork));
    }

    public override bool HasUnsavedWork => FilePath is null || IsLayoutDirty;

    public override bool NeedsCloseConfirmation => HasUnsavedWork;

    /// <summary>Closing the tab forgets its autosave, so it asks first.</summary>
    public override async Task<bool> ConfirmCloseAsync()
    {
        _discarding = false;
        if (!HasUnsavedWork) return true;
        if (_hooks.Dialogs is not { } dialogs)
        {
            _hooks.Status.Error("These actions are not saved: save them first" + KeyHint.Suffix("file.save-script") + ".");
            return false;
        }
        var (title, question) = FilePath is { } file
            ? ("Unsaved changes", $"{Path.GetFileName(file)} has changed. Save it?")
            : ("Unsaved actions", $"The actions \"{Name}\" are not saved. Save them first?");
        switch (await dialogs.AskSaveDiscardAsync(title, question))
        {
            case SaveChoice.Save:
                await SaveAsync();
                return !HasUnsavedWork;   // cancelled or failed: keep the tab
            case SaveChoice.Discard:
                _discarding = true;
                FlushPersist();   // deletes the autosave now
                return true;
            default:
                return false;
        }
    }

    /// <summary>The file was renamed or moved (<paramref name="newPath"/>) or deleted (null).</summary>
    public void FollowFile(string? newPath)
    {
        FilePath = newPath;
        FlushPersist();
    }

    /// <summary>Ctrl+S: to its file, else (the first time) the "Save script" dialog of the library, or the file picker.</summary>
    [RelayCommand]
    public async Task SaveAsync()
    {
        try
        {
            if (FilePath is { } current)
            {
                await WriteAsync(current);
                return;
            }
            string? path = null, reserved = null;
            if (_hooks.Library is { } library && _hooks.Dialogs is { } dialogs)
            {
                var dialog = new SaveScriptViewModel(library, FileName, extension: ActionSheetFile.Extension);
                if (!await dialogs.ShowSaveScriptAsync(dialog)) return;
                if (!dialog.UseFilePicker) path = reserved = dialog.SavedPath ?? "";
                if (path == "") return;
            }
            path ??= await PickAsync();
            if (path is null) return;
            try
            {
                await WriteAsync(path);
            }
            finally
            {
                // Failed after the dialog: do not leave an empty file behind in the library.
                if (reserved is not null && FilePath != reserved && new FileInfo(reserved) is { Exists: true, Length: 0 }) File.Delete(reserved);
            }
        }
        catch (Exception e)
        {
            _hooks.Status.Error($"Cannot save the actions: {ErrorText.Describe(e)}");
        }
    }

    /// <summary>"Save as…": always the file picker; the tab follows the new file.</summary>
    [RelayCommand]
    public async Task SaveAsAsync()
    {
        try
        {
            if (await PickAsync() is { } path) await WriteAsync(path);
        }
        catch (Exception e)
        {
            _hooks.Status.Error($"Cannot save the actions: {ErrorText.Describe(e)}");
        }
    }

    private async Task<string?> PickAsync()
    {
        if (_hooks.Files is { } files)
            return await files.PickSaveAsync(FilePath is { } current ? Path.GetFileName(current) : FileName + ActionSheetFile.Extension);
        _hooks.Status.Error("Cannot save: no file dialog available.");
        return null;
    }

    // The title as a file name.
    private string FileName
    {
        get
        {
            var name = string.Concat(_sheetTitle.Split(Path.GetInvalidFileNameChars())).Trim().TrimEnd('.');
            return ScriptLibrary.ValidateName(name) is null ? name : "Actions";
        }
    }

    private async Task WriteAsync(string path)
    {
        // Under another extension it would open as a script.
        if (!ActionSheetFile.IsActionFile(path))
        {
            path += ActionSheetFile.Extension;
            if (File.Exists(path) && !string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase))
            {
                _hooks.Status.Error($"{path} already exists: choose that file to replace it.");
                return;
            }
        }
        var temp = path + ".tmp";
        var written = Layout();   // a step moved while writing leaves the tab dirty
        var title = _sheetTitle;
        var header = (Description, Icon);
        var width = Width;
        await File.WriteAllTextAsync(temp, ActionSheetFile.Serialize(ToSheet()), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);   // a failed write never truncates the file there was
        _savedLayout = written;
        _savedTitle = title;
        _savedHeader = header;
        _savedWidth = width;
        FilePath = path;
        OnLayoutChanged();
        FlushPersist();   // a saved tab keeps no copy
        _hooks.Status.Info($"Saved {path}");
        _hooks.FileUsed?.Invoke(path);
    }
}
