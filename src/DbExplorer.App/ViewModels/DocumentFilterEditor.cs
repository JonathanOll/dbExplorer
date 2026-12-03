using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Documents;

namespace DbExplorer.App.ViewModels;

/// <summary>
/// One filter row of a document tab, as typed. Nothing is checked here: the planner checks the whole bar on Apply and the
/// tab writes the row's message into <see cref="Error"/>.
/// </summary>
public sealed partial class DocumentFilterEditor : ObservableObject
{
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private FilterOp _op = FilterOp.Eq;
    [ObservableProperty] private string? _value;

    /// <summary><c>S</c>, <c>N</c> or <c>BOOL</c>.</summary>
    [ObservableProperty] private string _type = "S";

    /// <summary>The planner's message for this row after the last Apply, or null.</summary>
    [ObservableProperty] private string? _error;

    /// <summary>The operators offered, in <see cref="FilterOp"/> order (position i is <c>(FilterOp)i</c>).</summary>
    public static IReadOnlyList<string> OpChoices { get; } =
        ["=", "<>", "<", "<=", ">", ">=", "contains", "begins with", "exists", "not exists"];

    /// <summary>The value types offered.</summary>
    public static IReadOnlyList<string> TypeChoices { get; } = ["S", "N", "BOOL"];

    /// <summary>The position of <see cref="Op"/> in <see cref="OpChoices"/>, for a picker.</summary>
    public int OpChoice
    {
        get => (int)Op;
        set
        {
            if (value >= 0 && value < OpChoices.Count) Op = (FilterOp)value;
        }
    }

    /// <summary>The operator compares with a value: exists and not exists have none, so their value and type are hidden.</summary>
    public bool NeedsValue => Op is not (FilterOp.Exists or FilterOp.NotExists);

    partial void OnOpChanged(FilterOp value)
    {
        OnPropertyChanged(nameof(OpChoice));
        OnPropertyChanged(nameof(NeedsValue));
    }

    public static DocumentFilterEditor From(DocumentFilterSpec spec) =>
        new() { Name = spec.Name, Op = spec.Op, Value = spec.Value, Type = spec.Type };

    public DocumentFilterSpec ToSpec() => new(Name, Op, Value, Type);
}
