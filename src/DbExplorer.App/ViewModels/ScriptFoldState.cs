namespace DbExplorer.App.ViewModels;

/// <summary>
/// The folded ranges of a script tab while its editor is not shown (the tab control recreates the view): the start offsets
/// of the folded ranges, for exactly this text. Not saved to disk.
/// </summary>
public sealed record ScriptFoldState(string Text, IReadOnlyList<int> FoldedStarts);
