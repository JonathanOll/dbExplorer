using DbExplorer.App.Tests.Upgrade;
using DbExplorer.App.ViewModels;
using DbExplorer.Core.Model;
using DbExplorer.Core.Updates;

namespace DbExplorer.App.Tests.Updates;

public class WhatsNewCommandTests : ShellTestBase
{
    private readonly FakeUpgradeDialogs _dialogs = new();

    private static ChangelogRelease R(string version, params ChangelogEntry[] entries) => new(version, null, entries);

    private MainViewModel Main(string current, params ChangelogRelease[] releases)
    {
        var main = NewMain();
        main.UseWhatsNew(new WhatsNewCoordinator(_dialogs, () => releases, "o/r", AppVersion.ParseOrNull(current)));
        return main;
    }

    private static AppCommand Find(MainViewModel main) => main.Registry.Snapshot().Single(c => c.Id == "help.whats-new");

    [Fact]
    public async Task Command_OpensTheCurrentVersionEntries()
    {
        var main = Main("1.0.6", R("1.0.7", new ChangelogEntry("feat", null, "Seven")), R("1.0.6", new ChangelogEntry("fix", "grid", "Six")));

        await main.ShowWhatsNewCommand.ExecuteAsync(null);

        var vm = Assert.Single(_dialogs.WhatsNews);
        Assert.Equal("What's new in 1.0.6", vm.Header);
        Assert.Equal("Six", Assert.Single(vm.Groups.SelectMany(g => g.Items)).Text);
    }

    [Fact]
    public async Task Command_WithoutNotesForThisBuild_SaysSoInTheStatusBar_AndOpensNothing()
    {
        var main = Main("1.0.6");

        await main.ShowWhatsNewCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Equal("No release notes for this build", T.Fx.Status.Message);
    }

    [Fact]
    public async Task Command_VersionKnownButEmpty_SaysSo()
    {
        var main = Main("1.0.6", R("1.0.6"));

        await main.ShowWhatsNewCommand.ExecuteAsync(null);

        Assert.Empty(_dialogs.WhatsNews);
        Assert.Equal("No release notes for this build", T.Fx.Status.Message);
    }

    [Fact]
    public async Task PaletteEntry_RunsTheSameCommand()
    {
        var main = Main("1.0.6", R("1.0.6", new ChangelogEntry("feat", null, "Six")));
        var entry = Find(main);

        Assert.True(entry.IsEnabled);
        Assert.Equal("What's new", entry.Title);
        Assert.Null(entry.Shortcut);   // no shortcut: it would have to agree in three places
        await entry.Run!();

        Assert.Single(_dialogs.WhatsNews);
    }

    [Fact]
    public void PaletteEntry_IsUnavailableWhenNothingWasInstalled()
    {
        var main = NewMain();

        Assert.Equal("Not available here", Find(main).DisabledReason);
    }
}
