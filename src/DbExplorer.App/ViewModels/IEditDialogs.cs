using DbExplorer.Core.Model;
using DbExplorer.Core.Querying;

namespace DbExplorer.App.ViewModels;

/// <summary>Cancel is first on purpose: closing the dialog window with the X yields the default value, which must never save or discard.</summary>
public enum SaveChoice { Cancel, Save, Discard }

/// <summary>Modal interactions of the staged-editing flow; implemented by the window layer, faked in tests.</summary>
public interface IEditDialogs
{
    /// <summary>Pending edits are about to be lost: Save (goes through the SQL preview), Discard or Cancel.</summary>
    Task<SaveChoice> AskSaveDiscardAsync(string title, string message);

    /// <summary>
    /// Shows the statements that would run (display only, never executed); true when the user chose Apply.
    /// <paramref name="target"/> names where they would run (connection, server and database) and is shown with them.
    /// </summary>
    Task<bool> ShowSqlPreviewAsync(IReadOnlyList<string> statements, string target);

    /// <summary>Shows the virtual key dialog; the chosen key columns (<c>["*"]</c> = all), or null when cancelled.</summary>
    Task<string[]?> ShowVirtualKeyDialogAsync(VirtualKeyDialogViewModel viewModel);

    /// <summary>
    /// Shows the "Save script" dialog (name and library folder); true when the user confirmed or chose another location (the view
    /// model then says which). Implementations without the dialog keep the default: the save falls back to the file picker.
    /// </summary>
    Task<bool> ShowSaveScriptAsync(SaveScriptViewModel viewModel) => Task.FromResult(false);

    /// <summary>
    /// Shows the item editor of a document table. It returns once the dialog is closed; the write itself already happened through
    /// the view model's save delegate. Implementations without the dialog keep the default: nothing was saved.
    /// </summary>
    Task<DocumentItemEditResult> EditDocumentItemAsync(DocumentItemEditorViewModel viewModel) =>
        Task.FromResult(new DocumentItemEditResult(false));
}
