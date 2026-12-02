using Avalonia;
using Avalonia.Controls;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Views;

/// <summary>
/// The database icon of a connection. Neutral on purpose: it is tinted with the theme's icon brush (<c>DbxIcon</c>) whatever the
/// engine, because the colour identity of a connection is its colour chip, not its engine. Only the family changes the shape:
/// a document engine gets <c>IconDocumentDb</c>, every relational one <c>IconDatabase</c>. The brush is bound to the theme
/// resource, so it follows a light/dark switch while the app runs.
/// </summary>
public sealed class EngineIcon : PathIcon
{
    public static readonly StyledProperty<DbKind?> KindProperty = AvaloniaProperty.Register<EngineIcon, DbKind?>(nameof(Kind));

    private IDisposable? _shape;

    protected override Type StyleKeyOverride => typeof(PathIcon);

    public EngineIcon()
    {
        BindShape();
        Bind(ForegroundProperty, this.GetResourceObservable("DbxIcon"));
    }

    public DbKind? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    /// <summary>The resource key of the shape: by family, through the capabilities (never a test on one kind).</summary>
    public static string ShapeKey(DbKind? kind) =>
        kind is { } k && EngineCapabilities.For(k).IsDocument ? "IconDocumentDb" : "IconDatabase";

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KindProperty) BindShape();
    }

    private void BindShape()
    {
        _shape?.Dispose();
        _shape = Bind(DataProperty, this.GetResourceObservable(ShapeKey(Kind)));
    }
}
