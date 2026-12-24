using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Views;

/// <summary>The see-through picture of the dragged tab (its header and what it shows) that follows the pointer.</summary>
internal sealed class DragGhost : Window
{
    private const double PreviewWidth = 420;

    private DragGhost()
    {
        SystemDecorations = SystemDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;   // the drag keeps the pointer and the keyboard
        CanResize = false;
        Topmost = true;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
    }

    public static DragGhost For(TabViewModel tab, TabControl tabs)
    {
        var title = new TextBlock { Text = tab.TabTitle.TrimStart('•', ' '), Margin = new Thickness(12, 6), MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis };
        var header = new Border { Child = title, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        Theme(header, Border.BackgroundProperty, "DbxContentBg");
        var body = new Border { Width = PreviewWidth, Height = PreviewWidth * 0.6, BorderThickness = new Thickness(2), Child = Snapshot(tabs) };
        Theme(body, Border.BackgroundProperty, "DbxContentBg");
        Theme(body, Border.BorderBrushProperty, "DbxAccent");
        return new DragGhost { Content = new StackPanel { Opacity = 0.65, Children = { header, body } } };
    }

    private static void Theme(Border border, AvaloniaProperty property, string key) =>
        border.Bind(property, border.GetResourceObservable(key));

    private static Image? Snapshot(TabControl tabs)
    {
        var content = tabs.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "PART_SelectedContentHost");
        if (content is null || content.Bounds.Width < 1 || content.Bounds.Height < 1) return null;
        var bitmap = new RenderTargetBitmap(new PixelSize((int)content.Bounds.Width, (int)content.Bounds.Height));
        bitmap.Render(content);
        return new Image { Source = bitmap, Stretch = Stretch.UniformToFill, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    }

    /// <summary>Puts the header under the pointer, as if the tab were held by it.</summary>
    public void Follow(PixelPoint screen, Window over)
    {
        var scale = over.RenderScaling;
        Position = screen - new PixelPoint((int)(40 * scale), (int)(14 * scale));
        if (!IsVisible) Show();
    }
}
