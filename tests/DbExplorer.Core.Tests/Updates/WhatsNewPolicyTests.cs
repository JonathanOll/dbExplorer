using DbExplorer.Core.Updates;

namespace DbExplorer.Core.Tests.Updates;

public class WhatsNewPolicyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void FirstRun_RecordsOnly(string? lastSeen)
    {
        var d = WhatsNewPolicy.Decide(lastSeen, "1.0.48");

        Assert.Equal(WhatsNewAction.RecordOnly, d.Action);
        Assert.Null(d.From);
    }

    [Theory]
    [InlineData("1.0.1", "1.0.0")]
    [InlineData(null, "1.0.0")]
    [InlineData("1.0.1", "garbage")]
    [InlineData("1.0.1", "")]
    public void DevBuildOrUnknownCurrent_DoesNothing(string? lastSeen, string current)
    {
        var d = WhatsNewPolicy.Decide(lastSeen, current);

        Assert.Equal(WhatsNewAction.Nothing, d.Action);
        Assert.Null(d.From);
    }

    [Fact]
    public void SameVersion_DoesNothing()
    {
        Assert.Equal(WhatsNewAction.Nothing, WhatsNewPolicy.Decide("1.0.48", "1.0.48").Action);
        Assert.Equal(WhatsNewAction.Nothing, WhatsNewPolicy.Decide("v1.0.48", "1.0.48+abc").Action);
    }

    [Fact]
    public void Downgrade_RecordsOnly_ShowsNothing()
    {
        var d = WhatsNewPolicy.Decide("1.0.50", "1.0.48");

        Assert.Equal(WhatsNewAction.RecordOnly, d.Action);
        Assert.Null(d.From);
    }

    [Fact]
    public void Upgrade_ShowsFromLastSeen()
    {
        var d = WhatsNewPolicy.Decide("1.0.9", "1.0.10");

        Assert.Equal(WhatsNewAction.Show, d.Action);
        Assert.Equal("1.0.9", d.From);
    }

    [Fact]
    public void UnparsableLastSeen_RecordsOnly()
    {
        var d = WhatsNewPolicy.Decide("corrupt", "1.0.48");

        Assert.Equal(WhatsNewAction.RecordOnly, d.Action);
        Assert.Null(d.From);
    }
}
