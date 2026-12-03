using DbExplorer.Core.Documents;

namespace DbExplorer.Core.Tests;

public class ScanGuardTests
{
    private const long Mb = 1_048_576L;

    [Fact]
    public void Query_NeverAsks() =>
        Assert.False(ScanGuard.NeedsConfirmation(DocumentMode.Query, 500_000 * Mb, 100));

    [Fact]
    public void UnknownSize_DoesNotAsk() =>
        Assert.False(ScanGuard.NeedsConfirmation(DocumentMode.Scan, null, 100));

    [Fact]
    public void AtTheThreshold_DoesNotAsk() =>
        Assert.False(ScanGuard.NeedsConfirmation(DocumentMode.Scan, 100 * Mb, 100));

    [Fact]
    public void OneByteOver_Asks() =>
        Assert.True(ScanGuard.NeedsConfirmation(DocumentMode.Scan, 100 * Mb + 1, 100));

    [Fact]
    public void ThresholdZero_AsksForAnyNonEmptyTable()
    {
        Assert.True(ScanGuard.NeedsConfirmation(DocumentMode.Scan, 1, 0));
        Assert.False(ScanGuard.NeedsConfirmation(DocumentMode.Scan, 0, 0));
    }

    [Fact]
    public void EstimateRcu_IsOneUnitPerEightKilobytes_RoundedUp()
    {
        Assert.Equal(1000, ScanGuard.EstimateRcu(8192 * 1000));
        Assert.Equal(1, ScanGuard.EstimateRcu(1));
        Assert.Equal(0, ScanGuard.EstimateRcu(0));
    }

    [Fact]
    public void ConfirmMessage_NamesTheTableTheSizeAndTheCost()
    {
        var text = ScanGuard.ConfirmMessage("orders", 4_500_000_000);

        Assert.Contains("\"orders\"", text);
        Assert.Contains("about 4.2 GB", text);
        Assert.Contains("about 550,000 read capacity units (RCU)", text);
        Assert.EndsWith("A Query on a key is cheaper.", text);
    }

    [Fact]
    public void ConfirmMessage_ForTheTable_IsTheSpecSentence() =>
        Assert.Equal(
            "Scan the whole table \"orders\"? It is about 5.0 MB, a full Scan reads about 640 read capacity units (RCU) and is "
            + "billed on provisioned or on-demand tables. A Query on a key is cheaper.",
            ScanGuard.ConfirmMessage("orders", 5 * 1_048_576L));

    [Fact]
    public void ConfirmMessage_ForAnIndex_NamesTheIndexAndItsTable() =>
        Assert.Equal(
            "Scan the whole index \"byStatus\" of table \"orders\"? It is about 5.0 MB, a full Scan reads about 640 read capacity "
            + "units (RCU) and is billed on provisioned or on-demand tables. A Query on a key is cheaper.",
            ScanGuard.ConfirmMessage("orders", 5 * 1_048_576L, "byStatus"));

    [Theory]
    [InlineData(500, "500 B")]
    [InlineData(2048, "2.0 KB")]
    [InlineData(5 * 1_048_576L, "5.0 MB")]
    public void ConfirmMessage_ScalesTheUnit(long size, string shown) =>
        Assert.Contains("about " + shown, ScanGuard.ConfirmMessage("t", size));
}
