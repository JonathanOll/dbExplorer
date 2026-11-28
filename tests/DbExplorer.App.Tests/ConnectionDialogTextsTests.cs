using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

/// <summary>The small texts of the connection dialog: default ports as hints, the empty folder choice, when the notes show.</summary>
public class ConnectionDialogTextsTests
{
    private static ConnectionDialogViewModel Vm(IReadOnlyList<string>? folders = null) => new(new PlainProtector(), folders ?? [], []);

    [Fact]
    public void PortWatermark_IsTheDefaultPortOfTheEngine()
    {
        var vm = Vm();
        Assert.Equal("5432", vm.PortWatermark);

        vm.Kind = DbKind.SqlServer;
        Assert.Equal("1433", vm.PortWatermark);
        vm.Kind = DbKind.Sqlite;
        Assert.Equal("", vm.PortWatermark);
        Assert.Equal("22", vm.SshPortWatermark);
    }

    [Fact]
    public void NoFolder_ReadsNone_LikeTheEnvironment_UnlessAFolderIsNamedNone()
    {
        var vm = Vm(["Production"]);
        Assert.Equal("None", vm.FolderChoices[0]);
        Assert.Equal("None", vm.SelectedFolderChoice);
        vm.SelectedFolderChoice = "Production";
        vm.SelectedFolderChoice = "None";
        Assert.Null(vm.Folder);

        var clash = Vm(["None"]);
        Assert.Equal("(no folder)", clash.FolderChoices[0]);
        clash.SelectedFolderChoice = "None";
        Assert.Equal("None", clash.Folder);   // the real folder stays choosable
    }

    [Fact]
    public void ProductionHint_ShowsOnlyForProduction()
    {
        var vm = Vm();
        Assert.False(vm.ShowProductionHint);

        vm.SelectedEnvironment = DbEnvironment.Production;
        Assert.True(vm.ShowProductionHint);
    }

    [Fact]
    public void TestTip_SaysWhyTheButtonIsOff_WhileTesting()
    {
        var vm = Vm();
        Assert.Equal("Try to connect with these settings", vm.TestTip);

        vm.IsTesting = true;
        Assert.Equal("A test is running: wait for it, or cancel it.", vm.TestTip);
    }
}
