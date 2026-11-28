using DbExplorer.App.ViewModels;

namespace DbExplorer.App.Tests;

/// <summary>The value viewer: JSON is indented for reading, other text is shown as stored, Copy keeps the original.</summary>
public class ValueViewerViewModelTests
{
    [Fact]
    public void Json_IsIndented_ButCopyKeepsTheOriginal()
    {
        var vm = new ValueViewerViewModel("doc", "{\"a\":1,\"b\":[2]}", isBinary: false);

        Assert.True(vm.IsJson);
        Assert.Contains("\n", vm.Shown);
        Assert.Contains("\"a\": 1", vm.Shown);
        Assert.Equal("{\"a\":1,\"b\":[2]}", vm.CopyText);
        Assert.Equal("JSON, indented for reading", vm.KindText);
    }

    [Theory]
    [InlineData("plain text")]
    [InlineData("{not json}")]
    [InlineData("42")]
    public void NotAJsonObjectOrArray_IsShownAsStored(string value)
    {
        var vm = new ValueViewerViewModel("c", value, isBinary: false);

        Assert.False(vm.IsJson);
        Assert.Equal(value, vm.Shown);
        Assert.Equal($"Text, {value.Length} characters", vm.KindText);
    }

    [Fact]
    public void Binary_CountsItsBytes_AndIsNeverParsed()
    {
        var vm = new ValueViewerViewModel("b", "0x0A0B0C", isBinary: true);

        Assert.False(vm.IsJson);
        Assert.Equal("Binary, 3 bytes (hex)", vm.KindText);
    }
}
