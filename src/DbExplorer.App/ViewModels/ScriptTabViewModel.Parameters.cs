using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// Query parameters (<c>@id</c>, <c>:from</c>, <c>$1</c>, <c>?</c>, see <see cref="ScriptParameters"/>). A run whose
/// statements have some asks for their values inline, in a band over the editor, pre-filled with what this tab was given
/// last; the values are bound as real command parameters, never pasted into the SQL. "Parameters…" opens the same band to
/// edit the remembered values without running.
/// </summary>
public sealed partial class ScriptTabViewModel
{
    private readonly Dictionary<string, ParameterValue> _parameterValues = new(StringComparer.Ordinal);
    private TaskCompletionSource<bool>? _parameterPrompt;

    /// <summary>The values given to the parameters of this tab, by name: what the next prompt shows.</summary>
    public IReadOnlyDictionary<string, ParameterValue> RememberedParameters => _parameterValues;

    /// <summary>The rows of the band while it is open.</summary>
    public ObservableCollection<ParameterInputViewModel> ParameterInputs { get; } = [];

    /// <summary>The band's title while it is open; null when it is closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasParameterPrompt))]
    private string? _parameterPromptText;

    /// <summary>The band edits the remembered values ("Parameters…"): its button saves instead of running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ParameterPromptAction), nameof(ParameterPromptActionTip))]
    private bool _parameterPromptIsEdit;

    public bool HasParameterPrompt => ParameterPromptText is not null;

    public string ParameterPromptAction => ParameterPromptIsEdit ? "Save" : "Run";

    public string ParameterPromptActionTip => ParameterPromptIsEdit
        ? "Keep these values for the next runs of this tab (Enter)"
        : "Run with these values, sent as parameters (Enter)";

    /// <summary>
    /// The distinct parameters of the statements, in the order they appear (a name used by several statements is asked once).
    /// SQL Server compares names without case, like the server.
    /// </summary>
    public static IReadOnlyList<string> ParametersOf(IEnumerable<ScriptStatement> statements, DbKind kind)
    {
        var seen = new HashSet<string>(kind == DbKind.SqlServer ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var names = new List<string>();
        foreach (var s in statements)
            foreach (var p in ScriptParameters.Find(s.Text, kind))
                if (seen.Add(p.Name)) names.Add(p.Name);
        return names;
    }

    /// <summary>
    /// Asks for the values of the statements' parameters: one for each of them, or null when there is none (the text is
    /// sent as written). Cancelled: nothing must run.
    /// </summary>
    private async Task<(bool Cancelled, IReadOnlyDictionary<string, ParameterValue>? Values)> AskParametersAsync(
        IReadOnlyList<ScriptStatement> statements, DbKind kind)
    {
        var names = ParametersOf(statements, kind);
        if (names.Count == 0) return (false, null);

        if (!await OpenParameterBandAsync(names, kind, edit: false))
        {
            _status.Info("Nothing was run.");
            return (true, null);
        }
        var values = new Dictionary<string, ParameterValue>(kind == DbKind.SqlServer ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var name in names) values[name] = Remembered(name, kind)!;
        return (_closed, values);
    }

    private ParameterValue? Remembered(string name, DbKind kind) =>
        _parameterValues.TryGetValue(name, out var v) ? v
        : kind == DbKind.SqlServer ? _parameterValues.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value
        : null;

    /// <summary>Shows the band for <paramref name="names"/>; true once the values were accepted (and remembered).</summary>
    private async Task<bool> OpenParameterBandAsync(IReadOnlyList<string> names, DbKind kind, bool edit)
    {
        ParameterInputs.Clear();
        foreach (var name in names) ParameterInputs.Add(new ParameterInputViewModel(name, Remembered(name, kind), kind));
        ParameterPromptIsEdit = edit;
        ParameterPromptText = edit
            ? "Values of the parameters of this script, used by its next runs"
            : names.Count == 1 ? "This run has a parameter: give its value" : $"This run has {names.Count} parameters: give their values";

        var answer = _parameterPrompt = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            return await answer.Task;
        }
        finally
        {
            if (ReferenceEquals(_parameterPrompt, answer)) _parameterPrompt = null;
            ParameterPromptText = null;
            ParameterPromptIsEdit = false;
            ParameterInputs.Clear();
        }
    }

    /// <summary>"Run" (or "Save") in the band, or Enter: checks every value against its type, remembers them and goes on.</summary>
    [RelayCommand]
    public void AcceptParameters()
    {
        if (_parameterPrompt is null) return;
        var valid = true;
        foreach (var input in ParameterInputs) valid &= input.Validate();
        if (!valid) return;   // the band stays open, the rows say what is wrong
        foreach (var input in ParameterInputs) _parameterValues[input.Name] = input.ToValue();
        _parameterPrompt.TrySetResult(true);
    }

    /// <summary>"Cancel" in the band, or Esc: nothing runs, the remembered values stay as they were.</summary>
    [RelayCommand]
    public void CancelParameters() => _parameterPrompt?.TrySetResult(false);

    /// <summary>"Parameters…": edits the remembered values of the script's parameters (and of those given before) without running.</summary>
    [RelayCommand]
    public async Task EditParametersAsync()
    {
        if (HasParameterPrompt || HasWriteCheck || IsRunning) return;
        var kind = Connection.Kind;
        var names = ParametersOf(ScriptSplitter.SplitForRun(Text, kind), kind).ToList();
        var comparer = kind == DbKind.SqlServer ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        names.AddRange(_parameterValues.Keys.Where(k => !names.Contains(k, comparer)));
        if (names.Count == 0)
        {
            _status.Info("This script has no parameters (@name, :name, $1 or ?, depending on the database).");
            return;
        }
        if (await OpenParameterBandAsync(names, kind, edit: true)) _status.Info("The parameter values are kept for the next runs of this tab.");
    }
}
