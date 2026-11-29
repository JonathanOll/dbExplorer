using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Plans;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Upgrade;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// The check made before a run: an UPDATE or DELETE without WHERE changes every row, which is far more often a statement
/// run half-selected than a wish. The tab asks inline (a band over the editor, "Don't run" focused) instead of a dialog.
/// </summary>
public sealed partial class ScriptTabViewModel
{
    private TaskCompletionSource<bool>? _writeCheck;

    /// <summary>The question of the band over the editor while a run waits for an answer; null when nothing is asked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWriteCheck))]
    private string? _writeCheckText;

    /// <summary>Where the statements are, under the question ("Line 4: DELETE FROM orders").</summary>
    [ObservableProperty] private string? _writeCheckDetail;

    public bool HasWriteCheck => WriteCheckText is not null;

    /// <summary>"Run and don't ask again" was chosen: this tab no longer checks (other tabs and new ones still do).</summary>
    public bool SkipWriteCheck { get; set; }

    /// <summary>
    /// True when the run may go on: nothing to ask, or the user chose to run anyway. Not asked when the read-only guard
    /// refuses the writes anyway, nor for an estimated plan (nothing runs).
    /// </summary>
    private async Task<bool> ConfirmUnboundedWritesAsync(IReadOnlyList<ScriptStatement> statements, PlanMode planRequest)
    {
        if (SkipWriteCheck || planRequest == PlanMode.Estimated) return true;
        var config = (_session ?? _hooks.FindSession?.Invoke(Connection.Id))?.Config ?? Connection;
        if (config.ReadOnly) return true;   // the guard comes first: it refuses these statements itself

        var found = FindUnboundedWrites(statements, Text, config.Kind);
        if (found.Count == 0) return true;

        var verbs = found.Select(f => f.Verb).Distinct().ToList();
        WriteCheckText = found.Count == 1
            ? $"This {found[0].Verb} has no WHERE: it affects every row. Run anyway?"
            : $"{found.Count} statements ({string.Join(", ", verbs)}) have no WHERE: each affects every row. Run anyway?";
        WriteCheckDetail = string.Join("   ", found.Take(3).Select(f => $"Line {f.Line}: {f.Preview}"))
                           + (found.Count > 3 ? $"   and {found.Count - 3} more" : "");

        var answer = _writeCheck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool run;
        try
        {
            run = await answer.Task;
        }
        finally
        {
            if (ReferenceEquals(_writeCheck, answer)) _writeCheck = null;
            WriteCheckText = null;
            WriteCheckDetail = null;
        }
        if (!run) _status.Info("Nothing was run.");
        return run && !_closed;
    }

    /// <summary>One statement without WHERE, located in the script: its line there and its first words.</summary>
    public sealed record UnboundedStatement(string Verb, int Line, string Preview);

    /// <summary>The UPDATE / DELETE without WHERE among the statements about to run, with their line in <paramref name="script"/>.</summary>
    public static IReadOnlyList<UnboundedStatement> FindUnboundedWrites(IReadOnlyList<ScriptStatement> statements, string script, Core.Model.DbKind kind)
    {
        var found = new List<UnboundedStatement>();
        foreach (var statement in statements)
            foreach (var write in ScriptAnalyzer.FindUnboundedWrites(statement.Text, kind))
            {
                var at = Math.Clamp(statement.Start + write.Offset, 0, script.Length);
                var line = 1 + script.AsSpan(0, at).Count('\n');
                var rest = statement.Text[write.Offset..];
                var end = rest.IndexOfAny(['\r', '\n']);
                var preview = (end < 0 ? rest : rest[..end]).Trim();
                if (preview.Length > 60) preview = preview[..59] + "…";
                found.Add(new UnboundedStatement(write.Verb, line, preview));
            }
        return found;
    }

    /// <summary>"Run anyway" in the band.</summary>
    [RelayCommand]
    public void RunWriteAnyway() => _writeCheck?.TrySetResult(true);

    /// <summary>"Don't run" in the band, or Esc: the safe choice.</summary>
    [RelayCommand]
    public void CancelWriteCheck() => _writeCheck?.TrySetResult(false);

    /// <summary>"Run, and don't ask again in this tab".</summary>
    [RelayCommand]
    public void RunWriteAndStopAsking()
    {
        if (_writeCheck is null) return;
        SkipWriteCheck = true;
        _writeCheck.TrySetResult(true);
    }
}
