using CommunityToolkit.Mvvm.ComponentModel;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.App.ViewModels;

/// <summary>One entry of the type dropdown of a parameter.</summary>
public sealed record ParameterTypeOption(ParameterType Type, string Label, string Hint)
{
    public override string ToString() => Label;
}

/// <summary>One row of the parameters band: the value typed for a parameter, how it is read, or NULL.</summary>
public sealed partial class ParameterInputViewModel : ObservableObject
{
    /// <summary>The dropdown, NULL aside: it is a check box of its own, so the type chosen stays when NULL is unticked.</summary>
    public static IReadOnlyList<ParameterTypeOption> Types { get; } =
    [
        new(ParameterType.Auto, "Auto", "Read from the text: a number, true / false, a date, else text"),
        new(ParameterType.Text, "Text", "Sent as typed, spaces included"),
        new(ParameterType.Integer, "Integer", "A whole number"),
        new(ParameterType.Decimal, "Decimal", "A number, with a dot for the decimals"),
        new(ParameterType.Boolean, "Boolean", "true / false (also 1 / 0, yes / no)"),
        new(ParameterType.DateTime, "Date/time", "yyyy-mm-dd, optionally followed by hh:mm:ss"),
    ];

    private readonly DbKind _kind;

    public ParameterInputViewModel(string name, ParameterValue? remembered, DbKind kind)
    {
        Name = name;
        _kind = kind;
        _text = remembered?.Text ?? "";
        _isNull = remembered?.Type == ParameterType.Null;
        _selectedType = Types.FirstOrDefault(t => t.Type == remembered?.Type) ?? Types[0];
    }

    /// <summary>As written in the script, sigil included (<c>@id</c>, <c>:from</c>, <c>$1</c>, <c>?2</c>).</summary>
    public string Name { get; }

    // Accessible names of the row's controls.
    public string ValueName => $"Value of {Name}";
    public string TypeName => $"Type of {Name}";
    public string NullName => $"{Name} is NULL";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TypeHint))]
    private string _text;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsValueEnabled), nameof(TypeHint))]
    private bool _isNull;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TypeHint))]
    private ParameterTypeOption _selectedType;

    /// <summary>Why the value cannot be sent as its type; null when it can (shown under the row).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error is not null;

    public bool IsValueEnabled => !IsNull;

    /// <summary>The dropdown's tooltip: what the type does, and for Auto what the text will be sent as.</summary>
    public string TypeHint => IsNull ? "NULL is sent: the value and the type are ignored"
        : SelectedType.Type == ParameterType.Auto
            ? $"{SelectedType.Hint}. Now: {Types.First(t => t.Type == ParameterValues.Infer(Text, _kind)).Label}"
            : SelectedType.Hint;

    public ParameterValue ToValue() => new(Text, IsNull ? ParameterType.Null : SelectedType.Type);

    partial void OnTextChanged(string value) => Error = null;

    partial void OnSelectedTypeChanged(ParameterTypeOption value) => Error = null;

    partial void OnIsNullChanged(bool value) => Error = null;

    /// <summary>Sets <see cref="Error"/> when the value is not of its type; true when it can be sent.</summary>
    public bool Validate()
    {
        Error = ParameterValues.TryConvert(ToValue(), _kind, out _, out var why) ? null : why;
        return Error is null;
    }
}
