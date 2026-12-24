using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>What one library section of the navigator holds: its files, its node and the folders left open.</summary>
/// <param name="Noun">One of its files, in a sentence: "script", "test set".</param>
internal sealed record LibrarySection(ScriptLibrary Library, LibrarySectionNodeViewModel Node, string Noun, Func<bool> Shown)
{
    public HashSet<string> Expanded { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string Name => Node.Title;
}
