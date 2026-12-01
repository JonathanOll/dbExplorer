using DbExplorer.App.Tests.Upgrade;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Updates;

namespace DbExplorer.App.Tests.Updates;

public class WhatsNewCoordinatorTests
{
    private static ChangelogEntry E(string kind, string text) => new(kind, null, text);

    private static ChangelogRelease R(string version, params ChangelogEntry[] entries) => new(version, null, entries);

    private static readonly IReadOnlyList<ChangelogRelease> Notes =
    [
        R("1.0.7", E("feat", "Seven")),
        R("1.0.6", E("fix", "Six")),
        R("1.0.5", E("feat", "Five")),
    ];

    private readonly FakeUpgradeDialogs _dialogs = new();
    private readonly List<string> _saved = [];

    private WhatsNewCoordinator Coordinator(string? current, IReadOnlyList<ChangelogRelease>? notes = null) =>
        new(_dialogs, () => notes ?? Notes, "o/r", AppVersion.ParseOrNull(current));

    [Fact]
    public async Task Upgrade_ShowsEverythingSinceLastSeen_AndSavesTheVersionOnce()
    {
        await Coordinator("1.0.7").RunAtStartupAsync("1.0.5", _saved.Add);

        var vm = Assert.Single(_dialogs.WhatsNews);
        Assert.Equal(["Seven", "Six"], vm.Groups.SelectMany(g => g.Items).Select(i => i.Text).Order());
        Assert.Equal("What's new since 1.0.5", vm.Header);
        Assert.Equal(["1.0.7"], _saved);
    }

    [Fact]
    public async Task SameVersion_ShowsAndSavesNothing()
    {
        await Coordinator("1.0.7").RunAtStartupAsync("1.0.7", _saved.Add);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task FirstRun_OnlyRecordsTheVersion()
    {
        await Coordinator("1.0.7").RunAtStartupAsync(null, _saved.Add);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Equal(["1.0.7"], _saved);
    }

    [Fact]
    public async Task Downgrade_OnlyRecordsTheLowerVersion()
    {
        await Coordinator("1.0.5").RunAtStartupAsync("1.0.7", _saved.Add);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Equal(["1.0.5"], _saved);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1.0.0")]
    public async Task DevBuild_DoesNothing_AndRecordsNothing(string? current)
    {
        await Coordinator(current).RunAtStartupAsync("1.0.5", _saved.Add);
        await Coordinator(current).RunAtStartupAsync(null, _saved.Add);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Empty(_saved);
    }

    [Fact]
    public async Task UpgradeWithoutAnyEntry_DoesNotOpenTheWindow_ButAdvancesLastSeen()
    {
        await Coordinator("1.0.7", [R("1.0.7"), R("1.0.6")]).RunAtStartupAsync("1.0.5", _saved.Add);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Equal(["1.0.7"], _saved);
    }

    [Fact]
    public async Task UpgradeWithoutAChangelog_AdvancesLastSeen_WithoutAWindow()
    {
        await Coordinator("1.0.7", []).RunAtStartupAsync("1.0.5", _saved.Add);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Equal(["1.0.7"], _saved);
    }

    [Fact]
    public async Task LastSeen_IsSavedBeforeTheWindowOpens()
    {
        var order = new List<string>();
        var dialogs = new OrderingDialogs(() => order.Add("window"));

        await new WhatsNewCoordinator(dialogs, () => Notes, "o/r", AppVersion.ParseOrNull("1.0.7"))
            .RunAtStartupAsync("1.0.5", v => order.Add("save " + v));

        Assert.Equal(["save 1.0.7", "window"], order);
    }

    [Fact]
    public async Task AFailure_NeverEscapes()
    {
        var failing = new WhatsNewCoordinator(_dialogs, () => throw new IOException("disk"), "o/r", AppVersion.ParseOrNull("1.0.7"));

        await failing.RunAtStartupAsync("1.0.5", _saved.Add);

        var throwingSave = Coordinator("1.0.7");
        await throwingSave.RunAtStartupAsync("1.0.5", _ => throw new IOException("config locked"));
        Assert.Empty(_dialogs.WhatsNews);
    }

    [Fact]
    public async Task ShowCurrent_OpensTheRunningVersionOnly()
    {
        var shown = await Coordinator("1.0.6").ShowCurrentAsync();

        Assert.True(shown);
        var vm = Assert.Single(_dialogs.WhatsNews);
        Assert.Equal("What's new in 1.0.6", vm.Header);
        Assert.Equal("Six", Assert.Single(vm.Groups.SelectMany(g => g.Items)).Text);
    }

    [Fact]
    public async Task ShowCurrent_NothingToShow_ReturnsFalse_AndOpensNothing()
    {
        Assert.False(await Coordinator("1.0.9").ShowCurrentAsync());              // version not in the changelog
        Assert.False(await Coordinator("1.0.7", []).ShowCurrentAsync());           // build without a changelog
        Assert.False(await Coordinator("1.0.7", [R("1.0.7")]).ShowCurrentAsync()); // known, but nothing to say
        Assert.False(await Coordinator(null).ShowCurrentAsync());                  // dev build
        Assert.Empty(_dialogs.WhatsNews);
    }

    private sealed class OrderingDialogs(Action onWhatsNew) : IUpgradeDialogs
    {
        public Task<bool> ShowOptionsAsync(SettingsViewModel viewModel) => Task.FromResult(false);
        public Task ShowUpgradeAsync(UpgradeViewModel viewModel) => Task.CompletedTask;

        public Task ShowWhatsNewAsync(WhatsNewViewModel viewModel)
        {
            onWhatsNew();
            return Task.CompletedTask;
        }
    }
}
