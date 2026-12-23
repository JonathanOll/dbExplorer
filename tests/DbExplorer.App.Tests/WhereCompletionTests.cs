using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

/// <summary>The autocomplete of a table tab's WHERE box.</summary>
public class WhereCompletionTests : IDisposable
{
    private readonly TableTabFixture _t = new();
    public void Dispose() => _t.Dispose();

    [Fact]
    public async Task OffersTheColumnsOfTheTable_ReplacingTheTypedWord()
    {
        var tab = await _t.OpenTab("customers");

        var items = tab.CompleteWhere("id > 1 and na", 13);

        var name = items[0];
        Assert.Equal("name", name.Text);
        Assert.Equal(11, name.ReplaceStart);
        Assert.Equal(2, name.ReplaceLength);
        Assert.Empty(tab.CompleteWhere("name = 'na", 10));   // inside a string
    }

    [AvaloniaFact]
    public async Task Typing_OpensTheList_AndEnterAccepts_ThenEnterApplies()
    {
        var tab = await _t.OpenTab("customers");
        var view = new TableTabView { DataContext = tab };
        var window = new Window { Content = view, Width = 1100, Height = 700 };
        window.Show();
        try
        {
            tab.FiltersVisible = true;
            Dispatcher.UIThread.RunJobs();
            var box = view.FindControl<TextBox>("WhereBox")!;
            box.Focus();

            window.KeyTextInput("na");
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.IsWhereCompletionOpen);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("name", box.Text);
            Assert.Equal(4, box.CaretIndex);
            Assert.False(view.IsWhereCompletionOpen);
            Assert.True(tab.IsFilterDirty);

            window.KeyTextInput(" is not null");
            Dispatcher.UIThread.RunJobs();
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.False(tab.IsFilterDirty);
        }
        finally
        {
            window.Close();
        }
    }
}
