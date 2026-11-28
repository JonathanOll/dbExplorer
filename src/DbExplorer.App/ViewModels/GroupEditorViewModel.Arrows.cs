using DbExplorer.Core.Model;

namespace DbExplorer.App.ViewModels;

/// <summary>The arrow buttons between the two lists: each is live only when it has something to do, its tooltip says what or why not.</summary>
public sealed partial class GroupEditorViewModel
{
    private int _pickedCandidates;
    private IReadOnlyList<ConnectionConfig> _pickedMembers = [];

    /// <summary>What is selected in the two lists (the view reads the list boxes, the rules are here).</summary>
    public void SetPicked(int candidates, IReadOnlyList<ConnectionConfig> members)
    {
        _pickedCandidates = candidates;
        _pickedMembers = members;
        foreach (var name in new[]
                 {
                     nameof(CanAdd), nameof(AddTip), nameof(CanRemove), nameof(RemoveTip),
                     nameof(CanMoveUp), nameof(MoveUpTip), nameof(CanMoveDown), nameof(MoveDownTip),
                 })
            OnPropertyChanged(name);
    }

    private List<int> PickedIndexes => _pickedMembers.Select(m => Selected.IndexOf(m)).Where(i => i >= 0).ToList();

    public bool CanAdd => _pickedCandidates > 0;

    public string AddTip => CanAdd ? "Add the selected connections (Enter)" : "Select connections on the left to add them";

    public bool CanRemove => PickedIndexes.Count > 0;

    public string RemoveTip => CanRemove ? "Remove the selected members (Delete)" : "Select members on the right to remove them";

    public bool CanMoveUp => PickedIndexes is { Count: > 0 } picked && picked.Min() > 0;

    public string MoveUpTip => CanMoveUp ? "Move up (Alt+Up)" : PickedIndexes.Count == 0 ? "Select a member to move it" : "Already first";

    public bool CanMoveDown => PickedIndexes is { Count: > 0 } picked && picked.Max() < Selected.Count - 1;

    public string MoveDownTip => CanMoveDown ? "Move down (Alt+Down)" : PickedIndexes.Count == 0 ? "Select a member to move it" : "Already last";
}
