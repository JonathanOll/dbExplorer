using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DbExplorer.App.ViewModels;

/// <summary>A step minimised to its title row, which still says how the action went.</summary>
public sealed partial class ActionCardViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MinimiseTip), nameof(ShowsDescription), nameof(ShowsSql), nameof(ShowsResults), nameof(CanResizeHeight),
        nameof(ShowsFailureInHeader), nameof(ShowsVerdictInHeader), nameof(ShowsStatusInHeader), nameof(ShowsBlockedInHeader))]
    private bool _isMinimised;

    partial void OnIsMinimisedChanged(bool value)
    {
        if (value) IsEnlarged = false;
    }

    [RelayCommand]
    private void ToggleMinimised() => IsMinimised = !IsMinimised;

    public string MinimiseTip => (IsMinimised ? "Restore the step" : "Minimise the step") + " (Alt+M)";

    public string MinimiseName => $"Minimise or restore {Label}";

    public bool ShowsDescription => Description is not null && !IsMinimised;

    public bool ShowsSql => IsSqlVisible && !IsMinimised;

    public bool CanResizeHeight => !IsEnlarged && !IsMinimised;

    /// <summary>The statement that stopped the last run, with its error: the result saying so is hidden when minimised.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FailureText), nameof(ShowsFailureInHeader), nameof(ShowsVerdictInHeader), nameof(ShowsStatusInHeader))]
    private string? _failedStatement;

    public string? FailureText => ErrorMessage ?? FailedStatement;

    public bool ShowsFailureInHeader => IsMinimised && FailureText is not null;

    public bool ShowsVerdictInHeader => IsMinimised && FailureText is null && HasVerdict;

    public bool ShowsStatusInHeader => IsMinimised && FailureText is null && !HasVerdict && StatusText is not null;

    public bool ShowsBlockedInHeader => IsMinimised && IsBlocked;
}
