using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DbExplorer.App.ViewModels;
using DbExplorer.App.Views;
using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.App.Tests;

public sealed class DocumentItemEditorDialogTests
{
    private static readonly TableDescription Table = new(
        "orders", [new KeyAttribute("pk", "S", KeyRole.Partition)], [], "PAY_PER_REQUEST", null, null, 2, 0, null, null, "ACTIVE");

    private static DocumentItem Item() => new([new("pk", new DocString("a")), new("name", new DocString("x"))]);

    private static async Task Pump(int rounds = 12)
    {
        for (var i = 0; i < rounds; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
        }
    }

    private static DocumentItemEditorViewModel Vm(Func<Task<bool>>? confirm = null, Func<EditPlan, Task<DocumentSaveResult>>? save = null) =>
        new(DocumentEditMode.Edit, Table, Item(), null,
            save ?? (_ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Done))), confirm, TimeSpan.Zero);

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [AvaloniaFact]
    public async Task Builds_WithOneAccentButton_AndTheEditorHoldsTheText()
    {
        var vm = Vm();
        var dialog = new DocumentItemEditorDialog(vm);
        dialog.Show();
        await Pump();

        var accent = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("accent")).ToList();
        Assert.Single(accent);
        Assert.Equal("Save the item", AutomationProperties.GetName(accent[0]));
        Assert.Equal(vm.Text, Named<AvaloniaEdit.TextEditor>(dialog, "Editor").Text);
        Assert.Equal("Edit item", dialog.Title);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task SaveDisabled_HasATooltipSayingWhy()
    {
        var vm = Vm();
        var dialog = new DocumentItemEditorDialog(vm);
        dialog.Show();
        await Pump();
        var save = Named<Button>(dialog, "SaveButton");

        Assert.False(save.IsEffectivelyEnabled);
        Assert.Equal("No change.", ToolTip.GetTip(save));
        Assert.True(ToolTip.GetShowOnDisabled(save));

        Named<AvaloniaEdit.TextEditor>(dialog, "Editor").Text = "{ nope";
        await Pump();

        Assert.False(save.IsEffectivelyEnabled);
        Assert.StartsWith("Line 1, column", (string)ToolTip.GetTip(save)!);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task TypingInTheEditor_FlowsToTheViewModel_AndEnablesSave()
    {
        var vm = Vm();
        var dialog = new DocumentItemEditorDialog(vm);
        dialog.Show();
        await Pump();

        Named<AvaloniaEdit.TextEditor>(dialog, "Editor").Text = vm.Text.Replace("\"x\"", "\"y\"");
        await Pump();

        Assert.True(vm.CanSave);
        Assert.True(Named<Button>(dialog, "SaveButton").IsEffectivelyEnabled);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task LoadCurrent_ReplacesTheEditorText()
    {
        var stored = new DocumentItem([new("pk", new DocString("a")), new("name", new DocString("theirs"))]);
        var vm = Vm(save: _ => Task.FromResult(new DocumentSaveResult(DocumentSaveStatus.Conflict, "changed", stored)));
        var dialog = new DocumentItemEditorDialog(vm);
        dialog.Show();
        await Pump();
        var editor = Named<AvaloniaEdit.TextEditor>(dialog, "Editor");
        editor.Text = vm.Text.Replace("\"x\"", "\"mine\"");
        await Pump();
        await vm.SaveCommand.ExecuteAsync(null);

        vm.LoadCurrentCommand.Execute(null);
        await Pump();

        Assert.Contains("theirs", editor.Text);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Esc_WithUnsavedText_Asks_AndKeepsTheDialogWhenRefused()
    {
        var asked = 0;
        var vm = Vm(confirm: () => { asked++; return Task.FromResult(false); });
        var dialog = new DocumentItemEditorDialog(vm);
        dialog.Show();
        await Pump();
        Named<AvaloniaEdit.TextEditor>(dialog, "Editor").Text = vm.Text.Replace("\"x\"", "\"y\"");
        await Pump();

        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        dialog.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Pump();

        Assert.Equal(1, asked);
        Assert.True(dialog.IsVisible);
        Assert.False(vm.IsClosed);
        dialog.Close();
    }

    [AvaloniaFact]
    public async Task Esc_WithoutChanges_Closes()
    {
        var asked = 0;
        var vm = Vm(confirm: () => { asked++; return Task.FromResult(true); });
        var dialog = new DocumentItemEditorDialog(vm);
        dialog.Show();
        await Pump();

        dialog.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await Pump();

        Assert.Equal(0, asked);
        Assert.True(vm.IsClosed);
        Assert.False(dialog.IsVisible);
    }

    [Fact]
    public void Axaml_HasNoHexColour()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "CLAUDE.md"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!, "src", "DbExplorer.App", "Views", "DocumentItemEditorDialog.axaml"));
        Assert.DoesNotMatch("#[0-9A-Fa-f]{3,8}\\b", xaml);
    }

    [AvaloniaFact]
    public async Task CreatingTheDialog_LoadsNoAwsSdkAssembly()
    {
        int Sdk() => AppDomain.CurrentDomain.GetAssemblies().Count(a => a.GetName().Name?.StartsWith("AWSSDK", StringComparison.Ordinal) == true);
        var before = Sdk();

        var dialog = new DocumentItemEditorDialog(Vm());
        dialog.Show();
        await Pump();
        dialog.Close();

        Assert.Equal(before, Sdk());
    }
}
