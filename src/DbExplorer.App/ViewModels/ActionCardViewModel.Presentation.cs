using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DbExplorer.App.ViewModels;

/// <summary>Where a step stands: what its marker on the timeline shows.</summary>
public enum StepState
{
    Idle,
    Running,

    /// <summary>The last run completed, and passed its checks when it has some.</summary>
    Passed,

    /// <summary>A statement failed, or a check did.</summary>
    Failed,

    /// <summary>Cancelled, or checks that could not say yes.</summary>
    Warning,
}

/// <summary>How a step reads in the runbook: its marker, its place among the others, what it says about its connection.</summary>
public sealed partial class ActionCardViewModel
{
    private enum RunOutcome
    {
        None,
        Completed,
        Failed,
        Cancelled,
    }

    private RunOutcome _outcome;

    private RunOutcome Outcome
    {
        get => _outcome;
        set => SetProperty(ref _outcome, value);
    }

    public string? Section => _action.Section;

    public string? Note => _action.Note;

    /// <summary>The icon asked for, else one that says what the step does.</summary>
    public string IconKey => ActionIconKeys.For(_action.Icon)
        ?? (Checks is { IsEmpty: false } ? "IconTick" : Risk switch
        {
            ActionRisk.Destructive => "IconDelete",
            ActionRisk.Write => "IconEdit",
            _ => "IconSearch",
        });

    // ---- set by the tab, which knows the other steps ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateTip))]
    private int _stepNumber = 1;

    /// <summary>The section, on the first step of a run of steps sharing it.</summary>
    [ObservableProperty] private string? _sectionHeading;

    [ObservableProperty] private bool _connectsFromPrevious;

    [ObservableProperty] private bool _connectsToNext;

    /// <summary>The tab uses more than one connection: each step then names its own.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsConnection), nameof(ShowsSafety))]
    private bool _severalConnections;

    public bool ShowsConnection => SeveralConnections;

    /// <summary>Production and read-only are said on the step even when its connection is named once, at the top.</summary>
    public bool ShowsSafety => !SeveralConnections && (IsReadOnly || Environment == Core.Model.DbEnvironment.Production);

    /// <summary>A failed statement says so in its own result, when that one is shown.</summary>
    public bool ShowsStatusLine => StatusText is not null && (FailedStatement is null || !ShowsResults);

    // ---- the marker ----

    public StepState State =>
        IsRunning ? StepState.Running
        : FailureText is not null || VerdictFailed ? StepState.Failed
        : VerdictWarns || Outcome == RunOutcome.Cancelled ? StepState.Warning
        : VerdictPassed || Outcome == RunOutcome.Completed ? StepState.Passed
        : StepState.Idle;

    public bool IsIdle => State == StepState.Idle;

    public bool IsPassed => State == StepState.Passed;

    public bool IsFailed => State == StepState.Failed;

    public bool IsWarning => State == StepState.Warning;

    /// <summary>The state in words: the colour and the shape of the marker are not the only signs.</summary>
    public string StateTip
    {
        get
        {
            var state = State switch
            {
                StepState.Running => "running",
                StepState.Passed => VerdictText is { } passed ? $"passed: {passed}" : "done",
                StepState.Failed => VerdictFailed ? $"failed: {VerdictText}" : "failed",
                StepState.Warning => VerdictText ?? "cancelled",
                _ => Checks is { IsEmpty: false } checks ? $"not run. Checks: {checks.Describe().ReplaceLineEndings(", ")}" : "not run",
            };
            return $"Step {StepNumber}, {Label}: {state}";
        }
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(StatusText) or nameof(ShowsResults) or nameof(FailedStatement))
            OnPropertyChanged(nameof(ShowsStatusLine));
        switch (e.PropertyName)
        {
            case nameof(IsRunning) or nameof(FailureText) or nameof(Verdict) or nameof(Outcome) or nameof(FailedStatement)
                or nameof(ErrorMessage):
                foreach (var name in new[] { nameof(State), nameof(IsIdle), nameof(IsPassed), nameof(IsFailed), nameof(IsWarning), nameof(StateTip) })
                    OnPropertyChanged(name);
                break;
            case nameof(Risk):
                OnPropertyChanged(nameof(IconKey));
                break;
            case nameof(Connection):
                OnPropertyChanged(nameof(ShowsSafety));
                break;
        }
    }
}
