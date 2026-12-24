using Avalonia;

namespace DbExplorer.App.ViewModels;

/// <summary>A move by drag and drop: the step's new index, and the insertion line to draw.</summary>
public sealed record StepDrop(int Index, Rect Line)
{
    private const double LineThickness = 3;

    /// <summary>
    /// Where dropping step <paramref name="dragged"/> at height <paramref name="y"/> would put it; null when nothing moves.
    /// <paramref name="steps"/> are stacked, and the line starts at <paramref name="left"/>, after the timeline.
    /// </summary>
    public static StepDrop? Find(IReadOnlyList<Rect> steps, int dragged, double y, double left)
    {
        if (dragged < 0 || dragged >= steps.Count) return null;
        var insert = 0;
        while (insert < steps.Count && y > steps[insert].Center.Y) insert++;
        var index = insert > dragged ? insert - 1 : insert;
        if (index == dragged) return null;
        var at = insert < steps.Count ? steps[insert].Y : steps[^1].Bottom;
        // Inside the gap above the step, which belongs to the one before.
        var top = Math.Max(0, at - 6 - LineThickness / 2);
        return new StepDrop(index, new Rect(left, top, Math.Max(0, steps[0].Width - left), LineThickness));
    }
}
