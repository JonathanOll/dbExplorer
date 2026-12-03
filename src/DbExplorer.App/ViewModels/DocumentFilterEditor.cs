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

    public static DocumentFilterEditor From(DocumentFilterSpec spec) =>
        new() { Name = spec.Name, Op = spec.Op, Value = spec.Value, Type = spec.Type };

    public DocumentFilterSpec ToSpec() => new(Name, Op, Value, Type);
}
