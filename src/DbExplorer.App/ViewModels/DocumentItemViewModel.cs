using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Documents;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// The selected item of a document tab as a tree of typed values. Only the attributes are built up front: a node creates
/// its children the first time they are asked for, so an item with a 20-level map or a 5,000-entry list costs its roots.
/// </summary>
public sealed class DocumentItemViewModel
{
    private readonly DocumentItem? _item;

    public DocumentItemViewModel(DocumentItem? item)
    {
        _item = item;
        Roots = item is null ? [] : item.Attributes.Select(a => new ItemNodeViewModel(this, a.Key, a.Value)).ToList();
    }

    public IReadOnlyList<ItemNodeViewModel> Roots { get; }

    /// <summary>How many nodes this viewer has built so far (proves that children are built on demand).</summary>
    public int NodesCreated { get; internal set; }

    /// <summary>The whole item as indented JSON, numbers as the server wrote them; empty without an item.</summary>
    public string ToJson() => _item is null ? "" : DocumentValueFormat.ItemToJson(_item, indented: true);
}

/// <summary>One value in the item viewer: <c>name  (TYPE)  value</c>.</summary>
public sealed partial class ItemNodeViewModel : ObservableObject
{
    /// <summary>Longer strings are cut for display (with an ellipsis); copying still gives the whole value.</summary>
    public const int MaxTextLength = 4_000;

    private readonly DocumentItemViewModel? _owner;
    private readonly DocumentValue? _value;
    private IReadOnlyList<ItemNodeViewModel>? _children;
    private IReadOnlyList<ItemNodeViewModel>? _placeholder;
    private string? _text;
    private bool _truncated;

    [ObservableProperty] private bool _isExpanded;

    // Kept trivial on purpose: a node is built for every row a tree shows, so it must not walk into its value.
    internal ItemNodeViewModel(DocumentItemViewModel owner, string name, DocumentValue value)
    {
        _owner = owner;
        _value = value;
        Name = name;
        owner.NodesCreated++;
    }

    // The placeholder child of a collapsed node: it gives the tree its expander without building the real children.
    private ItemNodeViewModel()
    {
        Name = "";
    }

    public string Name { get; }

    public string TypeLabel => _value is null ? "" : DocumentValueFormat.TypeLabel(_value);

    /// <summary>The full value of a scalar (cut past <see cref="MaxTextLength"/>), the size of a list or map, the members of a set.</summary>
    public string Text
    {
        get
        {
            if (_text is null) (_text, _truncated) = Display(_value);
            return _text;
        }
    }

    /// <summary>The text is cut for display; Copy gives the whole value.</summary>
    public bool IsTruncated
    {
        get
        {
            _ = Text;
            return _truncated;
        }
    }

    /// <summary>An empty string or an empty set: there, but with nothing in it (not a missing attribute).</summary>
    public bool IsEmptyValue => _value is DocString { Text.Length: 0 } or DocStringSet { Items.Count: 0 }
        or DocNumberSet { Items.Count: 0 } or DocBinarySet { Items.Count: 0 };

    public bool IsExpandable => ChildCount(_value) > 0;

    /// <summary>The values inside a map, a list or a set, built on first access; empty for a scalar.</summary>
    public IReadOnlyList<ItemNodeViewModel> Children => _children ??= BuildChildren();

    /// <summary>What a tree shows under this node: a placeholder while collapsed (it keeps the expander), the children once open.</summary>
    public IReadOnlyList<ItemNodeViewModel> ShownChildren =>
        IsExpanded || !IsExpandable ? Children : _placeholder ??= [new ItemNodeViewModel()];

    /// <summary>This value as indented JSON, numbers as written.</summary>
    public string CopyJson() => _value is null ? "" : DocumentValueFormat.ToJson(_value, indented: true);

    /// <summary>The whole value as plain text: a string or a number as is, anything else as JSON.</summary>
    public string CopyText() => _value switch
    {
        DocString s => s.Text,
        DocNumber n => n.Text,
        null => "",
        _ => CopyJson(),
    };

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ShownChildren));

    private IReadOnlyList<ItemNodeViewModel> BuildChildren()
    {
        var owner = _owner!;
        return _value switch
        {
            DocMap m => m.Entries.Select(e => new ItemNodeViewModel(owner, e.Key, e.Value)).ToList(),
            DocList l => l.Items.Select((v, i) => new ItemNodeViewModel(owner, $"[{i}]", v)).ToList(),
            DocStringSet s => s.Items.Select((v, i) => new ItemNodeViewModel(owner, $"[{i}]", new DocString(v))).ToList(),
            DocNumberSet s => s.Items.Select((v, i) => new ItemNodeViewModel(owner, $"[{i}]", new DocNumber(v))).ToList(),
            DocBinarySet s => s.Items.Select((v, i) => new ItemNodeViewModel(owner, $"[{i}]", new DocBinary(v))).ToList(),
            _ => [],
        };
    }

    private static int ChildCount(DocumentValue? value) => value switch
    {
        DocMap m => m.Entries.Count,
        DocList l => l.Items.Count,
        DocStringSet s => s.Items.Count,
        DocNumberSet s => s.Items.Count,
        DocBinarySet s => s.Items.Count,
        _ => 0,
    };

    private static (string Text, bool Truncated) Display(DocumentValue? value)
    {
        switch (value)
        {
            case null: return ("", false);
            case DocString s: return Cut(s.Text);
            case DocBinary b:
                // Base64 like the JSON copy; only the part that can be shown is encoded (3 bytes give 4 characters).
                var shownBytes = Math.Min(b.Bytes.Length, (MaxTextLength / 4 * 3) + 3);
                var encoded = Convert.ToBase64String(b.Bytes, 0, shownBytes);
                return encoded.Length <= MaxTextLength && shownBytes == b.Bytes.Length
                    ? (encoded, false)
                    : (encoded[..(MaxTextLength - 1)] + "…", true);
            case DocStringSet or DocNumberSet or DocBinarySet:
                var members = DocumentValueFormat.CellText(value, 0);
                return Cut(members);
            default:
                return (DocumentValueFormat.CellText(value, 0), false);
        }
    }

    private static (string, bool) Cut(string text) =>
        text.Length <= MaxTextLength ? (text, false) : (DocumentValueFormat.CellText(new DocString(text), MaxTextLength), true);
}
