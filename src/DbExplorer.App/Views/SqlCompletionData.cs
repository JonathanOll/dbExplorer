using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Snippets;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.Views;

/// <summary>
/// One line of the completion list: a monochrome icon by kind, the label in the code font, a dim detail on the right; the
/// item's <see cref="CompletionItem.Description"/> fills the detail pane next to the list (<see cref="DetailPane"/>). A snippet is inserted with its tab stops.
/// </summary>
internal sealed class SqlCompletionData(CompletionItem item) : ICompletionData
{
    private Control? _content;
    private Control? _description;

    public CompletionItem Item => item;

    public Avalonia.Media.IImage? Image => null;

    /// <summary>What the typed prefix is filtered against (the list narrows on it).</summary>
    public string Text => item.Filter;

    public object Content => _content ??= BuildContent();

    /// <summary>Null: AvaloniaEdit's own description tooltip follows the selected row; the view shows <see cref="DetailPane"/> in its own popup, top-aligned with the list.</summary>
    public object? Description => null;

    /// <summary>The detail pane card of this item; null when it has no description.</summary>
    public Control? DetailPane => item.Description is null ? null : _description ??= BuildDescription(item);

    public double Priority => 0;

    /// <summary>Takes the insertion over (several cursors: it goes in at each); given the item and the range it replaces, true when done.</summary>
    public Func<CompletionItem, int, int, bool>? AcceptAt { get; init; }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
    {
        // The list asks for an insertion when a non-identifier character is typed (space, comma, parenthesis...): that
        // only closes the list. The character is typed as usual and nothing is accepted. Enter and Tab accept.
        if (insertionRequestEventArgs is TextInputEventArgs) return;

        var document = textArea.Document;
        var start = completionSegment.Offset;
        var end = Math.Max(start, completionSegment.EndOffset);
        if (item.Kind != CompletionKind.Expansion)
        {
            // The window filters on what follows the opening quote the user typed; that quote is replaced too. Only then does the item
            // start before the segment: a quote that closes the previous name stays.
            if (item.ReplaceStart == start - 1 && document.GetCharAt(start - 1) is '"' or '[' or '`') start--;
            // The quote or bracket already closed after the caret (added by the editor) is replaced too: the item brings its own.
            if (start == item.ReplaceStart && start < end && end < document.TextLength
                && document.GetCharAt(start) is var opener and ('"' or '[' or '`') && document.GetCharAt(end) == (opener == '[' ? ']' : opener))
                end++;
        }

        if (AcceptAt?.Invoke(item, start, end) == true) return;
        if (item.Kind == CompletionKind.Snippet)
        {
            document.Remove(start, end - start);
            textArea.ClearSelection();
            textArea.Caret.Offset = start;
            BuildSnippet(item.Text).Insert(textArea);
            return;
        }
        document.Replace(start, end - start, item.Text);
        textArea.Caret.Offset = start + item.Text.Length;
    }

    /// <summary>The AvaloniaEdit snippet of a template: Tab moves between the fields, a repeated field follows the first one.</summary>
    internal static Snippet BuildSnippet(string template)
    {
        var snippet = new Snippet();
        var fields = new Dictionary<int, SnippetReplaceableTextElement>();
        foreach (var part in SqlSnippets.Parse(template))
        {
            switch (part)
            {
                case SnippetPart.Text t:
                    snippet.Elements.Add(new SnippetTextElement { Text = t.Value });
                    break;
                case SnippetPart.Field f when fields.TryGetValue(f.Index, out var first):
                    snippet.Elements.Add(new SnippetBoundElement { TargetElement = first });
                    break;
                case SnippetPart.Field f:
                    var field = new SnippetReplaceableTextElement { Text = f.Placeholder };
                    fields[f.Index] = field;
                    snippet.Elements.Add(field);
                    break;
                case SnippetPart.Caret:
                    snippet.Elements.Add(new SnippetCaretElement());
                    break;
            }
        }
        return snippet;
    }

    private Control BuildContent()
    {
        var key = item.Kind == CompletionKind.Column && item.Detail?.EndsWith("· PK", StringComparison.Ordinal) == true;
        var icon = new PathIcon { Data = item.Kind switch
        {
            CompletionKind.Table => IconGeometry("IconTable"),
            CompletionKind.View => IconGeometry("IconView"),
            CompletionKind.Column => IconGeometry(key ? "IconKey" : "IconColumn"),
            CompletionKind.Schema => IconGeometry("IconSchema"),
            CompletionKind.Alias => IconGeometry("IconLink"),
            CompletionKind.Function => IconGeometry("IconFunction"),
            CompletionKind.Join => IconGeometry("IconDiagram"),
            CompletionKind.Expansion => IconGeometry("IconColumn"),
            CompletionKind.Snippet => IconGeometry("IconScript"),
            CompletionKind.Parameter => IconGeometry("IconParameter"),
            _ => IconGeometry("IconKeyword"),
        } };
        icon.Classes.Add("cmpIcon");
        icon.Classes.Add(item.Kind.ToString().ToLowerInvariant());
        if (key) icon.Classes.Add("key");

        var label = new TextBlock { Text = item.Label };
        label.Classes.Add("cmpLabel");
        if (item.Kind == CompletionKind.Keyword) label.Classes.Add("keyword");
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("Auto,*,Auto") };
        grid.Classes.Add("cmpRow");
        grid.Children.Add(icon);
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        if (!string.IsNullOrEmpty(item.Detail))
        {
            var detail = new TextBlock { Text = item.Detail };
            detail.Classes.Add("cmpDetail");
            Grid.SetColumn(detail, 2);
            grid.Children.Add(detail);
        }
        return grid;
    }

    /// <summary>The detail pane: the first line as a title in the code font, the rest dim (code font too for SQL text).</summary>
    private static Control BuildDescription(CompletionItem item)
    {
        var lines = item.Description!.Split('\n');
        var panel = new StackPanel();
        panel.Classes.Add("cmpDoc");
        var title = new TextBlock { Text = lines[0] };
        title.Classes.Add("cmpDocTitle");
        panel.Children.Add(title);
        var code = item.Kind is CompletionKind.Snippet or CompletionKind.Expansion or CompletionKind.Join;
        if (lines.Length > 1)
        {
            var body = new TextBlock { Text = string.Join("\n", lines.Skip(1)) };
            body.Classes.Add("cmpDocBody");
            if (code) body.Classes.Add("code");
            panel.Children.Add(body);
        }
        var card = new Border { Child = panel };
        card.Classes.Add("cmpDocCard");
        return card;
    }

    private static Geometry? IconGeometry(string key) =>
        Avalonia.Application.Current?.TryGetResource(key, null, out var value) == true ? value as Geometry : null;
}
