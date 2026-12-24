namespace DbExplorer.App.ViewModels;

/// <summary>The step of an action tab a script was opened from.</summary>
/// <param name="Exists">False once the step or its tab is gone.</param>
/// <param name="Save">Given the SQL the script started from and the new one, changes the step; returns why it did not.</param>
public sealed record StepLink(Func<bool> Exists, Func<string, string, string?> Save);

public sealed partial class ScriptTabViewModel
{
    private StepLink? _step;

    /// <summary>
    /// Fills a new tab with the SQL of an action step: unchanged, it closes without asking; saving it changes the step. The
    /// link is not kept across restarts.
    /// </summary>
    public void ShowStep(string name, string sql, StepLink step)
    {
        _step = step;
        ShowDocument(name, sql);
    }

    // True when the step took care of the save; false to save to a file as usual.
    private bool SaveToStep()
    {
        if (_step is not { } step || FilePath is not null) return false;
        if (!step.Exists())
        {
            _step = null;
            return false;
        }
        var text = Text;
        if (step.Save(_savedText ?? "", text) is { } problem)
        {
            _status.Error(problem);
            return true;
        }
        _savedText = text;
        IsDirty = Text != _savedText;
        DiscardPersisted(keepOpen: true);
        _status.Info($"Saved in the step \"{DocumentName}\"");
        return true;
    }
}
