using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Model;
using DbExplorer.Core.Plans;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>The step as part of a section run.</summary>
public sealed partial class ActionCardViewModel
{
    /// <summary>The section starting at this step is being run.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionRunText), nameof(SectionRunTip), nameof(SectionRunName))]
    private bool _isSectionRunning;

    public string SectionRunText => IsSectionRunning ? "Stop section" : "Run section";

    public string SectionRunTip => IsSectionRunning
        ? "Stop the running step: the ones after it will not run"
        : "Run the steps of this section in order, up to the first one that does not pass";

    public string SectionRunName => $"{SectionRunText} {Section}";

    internal bool IsClosed => _closed;

    /// <summary>
    /// What the confirmation of a whole section says of this step; null when it asks nothing there: it only reads, cannot
    /// run, or is on production, where each step keeps its own confirmation.
    /// </summary>
    internal (string Connection, string Detail, bool Dangerous)? WriteToApprove()
    {
        Refresh();
        if (IsBlocked || Connection is not { ReadOnly: false } config || _hooks.Guard.IsProduction(config)) return null;
        var statements = ScriptSplitter.SplitForRun(Sql, config.Kind);
        var texts = statements.Select(s => s.Text).ToList();
        if (ProductionWrites.In(texts, config.Kind, PlanMode.None).Count == 0) return null;

        var everyRow = ScriptTabViewModel.FindUnboundedWrites(statements, Sql, config.Kind)
            .Select(f => f.Verb).Distinct()
            .Select(verb => $"{verb} without WHERE: it affects every row.")
            .ToList();
        var environment = config.Environment == DbEnvironment.None ? "" : $" ({config.Environment.Label()})";
        var detail = string.Join("\n", everyRow.Prepend($"{StepNumber}. {Label}").Append(Sql.Trim()));
        return (config.Name + environment, detail, everyRow.Count > 0 || DestructiveStatements.Summary(texts, config.Kind) is not null);
    }
}
