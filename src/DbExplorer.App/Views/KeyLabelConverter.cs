using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace DbExplorer.App.Views;

/// <summary>Shows a shortcut text or a <see cref="KeyGesture"/> with the labels of the user's keyboard layout (<see cref="KeyLabels"/>).</summary>
public sealed class KeyLabelConverter : IValueConverter
{
    public static KeyLabelConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        KeyGesture gesture => KeyLabels.Show(gesture),
        string text => KeyLabels.Show(text),
        _ => null,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
