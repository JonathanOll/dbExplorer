using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DbExplorer.App.Views;
using DbExplorer.Core.Shortcuts;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// One key box of a row. Gestures that print the same text (Ctrl+Pause and Ctrl+Cancel are both "Ctrl+Break") are one chip, so
/// <see cref="Remove"/> removes all of them: the user sees one shortcut, not two identical ones.
/// </summary>
public sealed class GestureChipViewModel
{
    public GestureChipViewModel(string text, IReadOnlyList<Gesture> gestures, bool canRemove, Action remove)
    {
        Text = text;
        Gestures = gestures;
        CanRemove = canRemove;
        Remove = new RelayCommand(remove, () => canRemove);
    }

    /// <summary>The US text of the key ("Ctrl+Shift+K"); the view prints it for the user's keyboard layout.</summary>
    public string Text { get; }

    /// <summary>The gestures behind the chip; empty for a fixed entry that is shown as text (a chord, a mouse gesture).</summary>
    public IReadOnlyList<Gesture> Gestures { get; }

    public bool CanRemove { get; }

    public IRelayCommand Remove { get; }
}

/// <summary>
/// One command of the Shortcuts page: its title, its keys as chips, and the state the row shows (customised, unassigned, fixed,
/// a message under the keys). The instance lives as long as the page; <see cref="Refresh"/> re-reads the keys when they change.
/// </summary>
public sealed partial class ShortcutRowViewModel : ObservableObject
{
    private readonly ShortcutsSettingsPage _page;

    internal ShortcutRowViewModel(ShortcutsSettingsPage page, ShortcutCommand command)
    {
        _page = page;
        Command = command;
    }

    public ShortcutCommand Command { get; }

    public string Title => Command.Title;

    /// <summary>The F1 wording of the command (the title when it has none).</summary>
    public string Description => Command.Description ?? Command.Title;

    public ObservableCollection<GestureChipViewModel> Gestures { get; } = [];

    /// <summary>A fixed command: its keys are reserved and cannot be edited.</summary>
    public bool IsFixed => !Command.Rebindable;

    public string? ReservedTooltip => !IsFixed ? null
        : Command.Display is not null
            ? "Fixed: this chord or mouse gesture is built in and cannot be changed."
            : "Fixed: this key belongs to the editor or the control it acts on and cannot be changed.";

    /// <summary>The keys as one text, "not assigned" when there are none: what the markdown copy and the plain list show.</summary>
    public string KeysText => Gestures.Count == 0 ? "not assigned" : string.Join(" / ", Gestures.Select(g => g.Text));

    /// <summary>The row's keys differ from the defaults.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    [NotifyPropertyChangedFor(nameof(ResetTooltip))]
    private bool _isCustomised;

    /// <summary>The Reset button's tooltip: the default keys it brings back, or why it is disabled.</summary>
    public string ResetTooltip => !IsCustomised ? "Already the default"
        : Command.Defaults.Count == 0 ? "Back to the default: not assigned"
        : "Back to the default: " + string.Join(" / ", Command.Defaults.Select(GestureKeys.UsText).Distinct().Select(KeyLabels.Show));

    /// <summary>The tooltip of the key box that adds a key.</summary>
    public string AddTooltip => Gestures.Count == 0 ? "Add a shortcut" : "Add another shortcut";

    /// <summary>A rebindable command with no key at all.</summary>
    [ObservableProperty] private bool _isUnassigned;

    /// <summary>Why the last edit was refused, or the warning that came with an applied one; null when there is nothing to say.</summary>
    [ObservableProperty] private string? _message;

    [ObservableProperty] private bool _messageIsWarning;

    /// <summary>The key box is waiting for a key press (set by <see cref="BeginCaptureCommand"/>, cleared by the view).</summary>
    [ObservableProperty] private bool _isCapturing;

    private bool CanBeginCapture() => !IsFixed;

    [RelayCommand(CanExecute = nameof(CanBeginCapture))]
    private void BeginCapture() => _page.BeginCapture(this);

    [RelayCommand(CanExecute = nameof(IsCustomised))]
    private void Reset() => _page.ResetRow(Command.Id);

    /// <summary>Gives the row the gesture the key box read (see <see cref="ShortcutsSettingsPage.AssignAsync"/>).</summary>
    [RelayCommand]
    private Task Assign(Gesture gesture) => _page.AssignAsync(Command.Id, gesture);

    internal void SetMessage(string? message, bool isWarning)
    {
        Message = message;
        MessageIsWarning = message is not null && isWarning;
    }

    /// <summary>Re-reads the keys from the map. Clears the message: it belonged to the state before the change.</summary>
    internal void Refresh(KeyBindingMap map)
    {
        Gestures.Clear();
        if (Command.Display is { } display)
            Gestures.Add(new GestureChipViewModel(display, [], false, () => { }));
        else
        {
            var id = Command.Id;
            foreach (var group in map.GesturesOf(id).GroupBy(GestureKeys.UsText))
            {
                var gestures = group.ToList();
                Gestures.Add(new GestureChipViewModel(group.Key, gestures, !IsFixed, () => _page.RemoveGestures(id, gestures)));
            }
        }

        IsCustomised = !IsFixed && map.IsCustomised(Command.Id);
        IsUnassigned = !IsFixed && Gestures.Count == 0;
        IsCapturing = false;
        SetMessage(null, false);
        OnPropertyChanged(nameof(KeysText));
        OnPropertyChanged(nameof(AddTooltip));
    }

    /// <summary>The query is in the title, the description or a key (typed in US text or as the user's keyboard prints it).</summary>
    internal bool Matches(string query)
    {
        var q = query.Trim();
        return Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || Description.Contains(q, StringComparison.OrdinalIgnoreCase)
            || Gestures.Any(g => g.Text.Contains(q, StringComparison.OrdinalIgnoreCase)
                || KeyLabels.Show(g.Text).Contains(q, StringComparison.OrdinalIgnoreCase));
    }
}
