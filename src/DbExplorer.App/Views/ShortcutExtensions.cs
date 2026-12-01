using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Markup.Xaml;
using DbExplorer.App.Settings;

namespace DbExplorer.App.Views;

/// <summary>
/// <c>{views:ShortcutGesture file.new-script}</c> for <c>MenuItem.InputGesture</c>: the first gesture of the command, or null
/// (no gesture text) when it has none. Live: a change in the settings repaints an open menu.
/// </summary>
public sealed class ShortcutGestureExtension(string id) : MarkupExtension
{
    public string Id { get; } = id;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        ShortcutBinding.Create(Id, (bindings, label) =>
            label is not null && bindings.GesturesOf(Id) is { Count: > 0 } gestures ? GestureKeys.ToKeyGesture(gestures[0]) : null);
}

/// <summary><c>{views:ShortcutText 'New SQL script', file.new-script}</c> for <c>ToolTip.Tip</c>: "New SQL script (Ctrl+N)", the bare text when unassigned.</summary>
public sealed class ShortcutTextExtension(string text, string id) : MarkupExtension
{
    public string Text { get; } = text;

    public string Id { get; } = id;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        ShortcutBinding.Create(Id, (_, label) => label is null ? Text : $"{Text} ({KeyLabels.Show(label)})");
}

/// <summary><c>{views:ShortcutKey file.new-script}</c> for the text of a <c>Border.kbd</c>; pair it with <see cref="ShortcutHasExtension"/> on the border.</summary>
public sealed class ShortcutKeyExtension(string id) : MarkupExtension
{
    public string Id { get; } = id;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        ShortcutBinding.Create(Id, (_, label) => label is null ? null : KeyLabels.Show(label));
}

/// <summary><c>{views:ShortcutHas file.new-script}</c> for <c>IsVisible</c>: false while the command has no key, so no empty key cap is drawn.</summary>
public sealed class ShortcutHasExtension(string id) : MarkupExtension
{
    public string Id { get; } = id;

    public override object ProvideValue(IServiceProvider serviceProvider) => ShortcutBinding.Create(Id, (_, label) => label is not null);
}

/// <summary>
/// A binding to the service's label indexer (<c>Texts[id]</c>), which raises a change when the key bindings change, with the
/// value shaped by a converter. Reflection binding with an explicit source: it does not depend on the DataContext or the
/// x:DataType of the view, and a detached control is not held by the service (ShortcutLabelsTests.ABoundKeyCap_IsNotHeldByTheService_OnceDetached).
/// </summary>
internal static class ShortcutBinding
{
    public static Binding Create(string id, Func<KeyBindingService, string?, object?> shape)
    {
        var bindings = KeyBindingService.Current;
        return new Binding($"{nameof(KeyBindingService.Texts)}[{id}]")
        {
            Source = bindings,
            Mode = BindingMode.OneWay,
            Converter = new Shaper(bindings, shape),
        };
    }

    private sealed class Shaper(KeyBindingService bindings, Func<KeyBindingService, string?, object?> shape) : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => shape(bindings, value as string);

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
    }
}
