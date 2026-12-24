using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

/// <summary>A connection the steps use, as the header names it.</summary>
public sealed record ActionConnectionChip(string Name, string ChipColor, DbKind Kind, DbEnvironment Environment, bool IsReadOnly);

/// <summary>The tab as a document: its header, how far it was run, and the place of each step on the timeline.</summary>
public sealed partial class ActionTabViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    private string? _description;

    /// <summary>One of <c>ActionIcons.Names</c>.</summary>
    [ObservableProperty] private string? _icon;

    public bool HasDescription => !string.IsNullOrEmpty(Description);

    [ObservableProperty] private IReadOnlyList<ActionConnectionChip> _connections = [];

    /// <summary>"2 of 5 run · 1 failed".</summary>
    public string RunSummary
    {
        get
        {
            var total = Cards.Count;
            var run = Cards.Count(c => c.State is StepState.Passed or StepState.Failed or StepState.Warning);
            var running = Cards.Count(c => c.State == StepState.Running);
            var failed = Cards.Count(c => c.State == StepState.Failed);
            var warnings = Cards.Count(c => c.State == StepState.Warning);
            var text = run == 0 ? total == 1 ? "1 step" : $"{total} steps" : $"{run} of {total} run";
            if (running > 0) text += $" · {running} running";
            if (failed > 0) text += $" · {failed} failed";
            if (warnings > 0) text += $" · {warnings} to check";
            return text;
        }
    }

    private void WatchPresentation()
    {
        foreach (var card in Cards) card.PropertyChanged += OnStepStateChanged;
        Cards.CollectionChanged += (_, e) =>
        {
            if (e.Action != NotifyCollectionChangedAction.Move)
            {
                foreach (ActionCardViewModel card in e.OldItems ?? Array.Empty<object>()) card.PropertyChanged -= OnStepStateChanged;
                foreach (ActionCardViewModel card in e.NewItems ?? Array.Empty<object>()) card.PropertyChanged += OnStepStateChanged;
            }
            Arrange();
        };
        Arrange();
    }

    private void OnStepStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ActionCardViewModel.State)) OnPropertyChanged(nameof(RunSummary));
    }

    // Numbers, section headings, the line between steps, and which connections there are: all depend on the whole list.
    private void Arrange()
    {
        var chips = Cards
            .GroupBy(c => (object?)c.Connection?.Id ?? c.BoundId ?? (object)c.ConnectionName)
            .Select(g => g.First())
            .Select(c => new ActionConnectionChip(c.ConnectionName, c.ChipColor, c.Kind, c.Environment, c.IsReadOnly))
            .ToList();
        if (!chips.SequenceEqual(Connections)) Connections = chips;

        for (var i = 0; i < Cards.Count; i++)
        {
            var card = Cards[i];
            card.StepNumber = i + 1;
            card.SeveralConnections = chips.Count > 1;
            card.SectionHeading = card.Section is { } section && (i == 0 || Cards[i - 1].Section != section) ? section : null;
        }
        // The line stops at a new section.
        for (var i = 0; i < Cards.Count; i++)
        {
            Cards[i].ConnectsFromPrevious = i > 0 && Cards[i].Section == Cards[i - 1].Section;
            Cards[i].ConnectsToNext = i + 1 < Cards.Count && Cards[i + 1].Section == Cards[i].Section;
        }
        OnPropertyChanged(nameof(RunSummary));
    }
}
