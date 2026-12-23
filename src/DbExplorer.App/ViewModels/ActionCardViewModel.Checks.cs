using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>The verdict of the rules of an action on its last result; only a run that completed has one.</summary>
public sealed partial class ActionCardViewModel
{
    public ActionChecks? Checks => _action.Checks;

    public string IdleText => Checks is not { } checks ? "Not run yet"
        : checks.Rules.Count + (checks.Rows is null ? 0 : 1) is var count && count == 1 ? "Not run yet · 1 check"
        : $"Not run yet · {count} checks";

    public string? IdleTip => Checks?.Describe();

    private ResultSetViewModel? _judged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerdict), nameof(VerdictText), nameof(VerdictPassed), nameof(VerdictFailed),
        nameof(VerdictWarns), nameof(VerdictTip), nameof(VerdictErrors), nameof(HasFilter), nameof(AllText), nameof(FailuresText),
        nameof(OkText),
        nameof(ShowsVerdictInHeader), nameof(ShowsStatusInHeader))]
    private CheckReport? _verdict;

    public bool HasVerdict => Verdict is not null;

    public string? VerdictText => Verdict?.Summary;

    public bool VerdictPassed => Verdict?.Kind == VerdictKind.Passed;

    public bool VerdictFailed => Verdict?.Kind == VerdictKind.Failed;

    /// <summary>Green so far only, or nothing was judged: never shown as a pass.</summary>
    public bool VerdictWarns => Verdict?.Kind is VerdictKind.Partial or VerdictKind.Nothing;

    public string? VerdictTip => Verdict is null ? null : "Checked:\n" + Checks!.Describe();

    /// <summary>The errors the summary does not already say.</summary>
    public string? VerdictErrors => Verdict is { } v && v.Errors.Where(e => e != v.Summary).ToList() is { Count: > 0 } errors
        ? string.Join("\n", errors)
        : null;

    public bool HasFilter => _judged is not null;

    public string AllText => $"All {Verdict?.Rows.Count}";

    public string FailuresText => $"Failures {Verdict?.FailedCount}";

    public string OkText => $"OK {Verdict?.Rows.Count - Verdict?.FailedCount}";

    public string FilterName => $"Rows of {Label} to show";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFilterAll), nameof(IsFilterFailures), nameof(IsFilterOk))]
    private CheckFilter _filter;

    public bool IsFilterAll => Filter == CheckFilter.All;

    public bool IsFilterFailures => Filter == CheckFilter.Failures;

    public bool IsFilterOk => Filter == CheckFilter.Ok;

    [RelayCommand]
    private void SetFilter(CheckFilter filter)
    {
        Filter = filter;
        _judged?.Filter(filter);
        // A second click on the pressed one unchecks the button: say again which one is on.
        OnPropertyChanged(nameof(IsFilterAll));
        OnPropertyChanged(nameof(IsFilterFailures));
        OnPropertyChanged(nameof(IsFilterOk));
    }

    private void ClearVerdict()
    {
        _judged = null;
        Verdict = null;
        Filter = CheckFilter.All;
    }

    // The last result set of the run is the one verified: what comes before prepares it.
    private void Judge(IReadOnlyList<StatementResultViewModel> results)
    {
        if (Checks is not { IsEmpty: false } checks) return;
        var set = results.LastOrDefault(r => r.HasSets)?.Sets[^1];
        var report = CheckEvaluator.Evaluate(checks,
            set is null ? null : new ResultSet(set.Columns.Select(c => c.Name).ToList(), set.Rows, set.Truncated));
        if (set is not null && report.HasRowRules)
        {
            set.Mark(report);
            _judged = set;
        }
        Verdict = report;
    }
}
