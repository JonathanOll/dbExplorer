using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

public class DbKindDialogTests : IDisposable
{
    private readonly TreeFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    public static TheoryData<DbKind> AllKinds() => new(Enum.GetValues<DbKind>());

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void EveryKind_CanBeSetOnTheDialog_WithoutThrowing(DbKind kind)
    {
        var vm = new ConnectionDialogViewModel(_fx.Protector, ["Company"], []);

        vm.Kind = kind;

        _ = vm.PortWatermark;
        var options = vm.AuthOptions;
        _ = vm.SelectedAuthOption;
        if (kind == DbKind.DynamoDb)
        {
            Assert.Equal("", vm.PortWatermark);
            Assert.Empty(options);
        }
    }
}
