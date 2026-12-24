using CommunityToolkit.Mvvm.Input;

namespace DbExplorer.App.ViewModels;

/// <summary>Running a whole section in one click.</summary>
public sealed partial class ActionTabViewModel
{
    /// <summary>
    /// Runs the steps of the section starting at <paramref name="first"/>, in order, and stops at the first one that does
    /// not pass. Writes are confirmed once for the whole section (production still confirms each step), and a step with a
    /// note waits for the user. Pressed again while it runs, it stops.
    /// </summary>
    // Sections may run side by side, and the same button stops its own.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunSectionAsync(ActionCardViewModel first)
    {
        var steps = Cards.SkipWhile(c => c != first).TakeWhile(c => c.Section == first.Section).ToList();
        if (first.IsSectionRunning)
        {
            foreach (var step in steps.Where(s => s.IsRunning)) step.Stop();
            return;
        }
        if (steps.Count == 0 || steps.Any(s => s.IsRunning))
        {
            _hooks.Status.Info($"A step of \"{first.Section}\" is already running.");
            return;
        }

        first.IsSectionRunning = true;
        try
        {
            var writes = steps.Select(s => s.WriteToApprove()).OfType<(string Connection, string Detail, bool Dangerous)>().ToList();
            if (writes.Count > 0)
            {
                var request = new ConfirmRequest(
                    $"Run section \"{first.Section}\"?",
                    $"This may change data on {string.Join(", ", writes.Select(w => w.Connection).Distinct())}.",
                    "Run", string.Join("\n\n", writes.Select(w => w.Detail)),
                    writes.Any(w => w.Dangerous) ? DialogTone.Danger : DialogTone.Warning);
                if (!await _hooks.Confirm.ConfirmAsync(request))
                {
                    _hooks.Status.Info($"{first.Section}: nothing was run.");
                    return;
                }
            }

            foreach (var step in steps)
            {
                // The tab may have closed or changed (Claude, undo) while the step before ran.
                if (step.IsClosed || !Cards.Contains(step)) return;
                step.Refresh();
                if (!step.CanRun)
                {
                    _hooks.Status.Error($"{first.Section}: stopped at \"{step.Label}\": {step.RunTip}");
                    return;
                }
                if (step != steps[0] && step.Note is { } note && !await _hooks.Confirm.ConfirmAsync(
                        new ConfirmRequest($"Before \"{step.Label}\"", note, "Continue", Tone: DialogTone.Info)))
                {
                    _hooks.Status.Info($"{first.Section}: stopped before \"{step.Label}\".");
                    return;
                }
                await step.RunInSectionAsync();
                if (step.State != StepState.Passed)
                {
                    _hooks.Status.Error($"{first.Section}: stopped at \"{step.Label}\".");
                    return;
                }
            }
        }
        finally
        {
            first.IsSectionRunning = false;
        }
    }
}
