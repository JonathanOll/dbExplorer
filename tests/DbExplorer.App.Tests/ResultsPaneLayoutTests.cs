using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.Tests.Settings;
using DbExplorer.App.Views;

namespace DbExplorer.App.Tests;

/// <summary>The editor / results split of a script tab: the share the user chose is kept and applied to the tabs that open.</summary>
[Collection(GlobalSettingsCollection.Name)]
public class ResultsPaneLayoutTests : IDisposable
{
    public void Dispose() => ResultsPaneLayout.Share = null;

    [Fact]
    public void Valid_KeepsOnlyARealShareInRange()
    {
        Assert.Equal(0.4, ResultsPaneLayout.Valid(0.4));
        Assert.Null(ResultsPaneLayout.Valid(null));
        Assert.Null(ResultsPaneLayout.Valid(0.05));
        Assert.Null(ResultsPaneLayout.Valid(0.95));
        Assert.Null(ResultsPaneLayout.Valid(double.NaN));
    }

    [AvaloniaFact]
    public void ANewScriptTab_StartsFromTheSavedShare()
    {
        ResultsPaneLayout.Share = 0.25;
        var view = new ScriptTabView();
        var window = new Window { Content = view, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var rows = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "SplitGrid").RowDefinitions;
        Assert.Equal(0.75, rows[0].Height.Value, 3);
        Assert.Equal(0.25, rows[2].Height.Value, 3);
        window.Close();
    }

    [AvaloniaFact]
    public void ANewScriptTab_WithNoSavedShare_KeepsTheDefaultProportions()
    {
        ResultsPaneLayout.Share = null;
        var view = new ScriptTabView();
        var window = new Window { Content = view, Width = 900, Height = 600 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var rows = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "SplitGrid").RowDefinitions;
        Assert.Equal(4, rows[0].Height.Value);
        Assert.Equal(6, rows[2].Height.Value);
        window.Close();
    }
}
