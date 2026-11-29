using Avalonia.Markup.Xaml;

namespace DbExplorer.App.Views;

/// <summary>
/// <c>{views:KeyLabel 'Ctrl+/'}</c>: a shortcut written for the US layout in a view, shown as the user's keyboard prints it
/// (<see cref="KeyLabels"/>). Read once, when the view loads.
/// </summary>
public sealed class KeyLabelExtension(string keys) : MarkupExtension
{
    public string Keys { get; } = keys;

    public override object ProvideValue(IServiceProvider serviceProvider) => KeyLabels.Show(Keys);
}
