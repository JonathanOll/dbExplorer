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
    // The top left corner of what the tab shows, at its real size: scaled down, its text cannot be read.
    private const double PreviewWidth = 560;
    private const double PreviewHeight = 340;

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
        var body = new Border { Width = PreviewWidth, Height = PreviewHeight, BorderThickness = new Thickness(2), ClipToBounds = true, Child = Snapshot(tabs) };
        Theme(body, Border.BackgroundProperty, "DbxContentBg");
        Theme(body, Border.BorderBrushProperty, "DbxAccent");
        return new DragGhost { Content = new StackPanel { Opacity = 0.85, Children = { header, body } } };
    }

    private static void Theme(Border border, AvaloniaProperty property, string key) =>
        border.Bind(property, border.GetResourceObservable(key));

    private static Image? Snapshot(TabControl tabs)
    {
        var content = tabs.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "PART_SelectedContentHost");
        if (content is null || content.Bounds.Width < 1 || content.Bounds.Height < 1) return null;
        // One bitmap pixel per screen pixel.
        var scale = TopLevel.GetTopLevel(tabs)?.RenderScaling ?? 1;
        var size = content.Bounds.Size;
        var bitmap = new RenderTargetBitmap(PixelSize.FromSize(size, scale), new Vector(96 * scale, 96 * scale));
        bitmap.Render(content);
        return new Image
        {
            Source = bitmap, Width = size.Width, Height = size.Height, Stretch = Stretch.Fill,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
    }

    /// <summary>Puts the header under the pointer, as if the tab were held by it.</summary>
    public void Follow(PixelPoint screen, Window over)
    {
        var scale = over.RenderScaling;
        Position = screen - new PixelPoint((int)(40 * scale), (int)(14 * scale));
        if (!IsVisible) Show();
    }
}
