using DbExplorer.App.ViewModels;
using DbExplorer.Core.Updates;

namespace DbExplorer.App.Tests.Updates;

public class WhatsNewViewModelTests
{
    private static ChangelogEntry E(string kind, string text, string? scope = null) => new(kind, scope, text);

    private static ChangelogRelease R(string version, params ChangelogEntry[] entries) => new(version, null, entries);

    [Fact]
    public void Groups_AreNewFixedFaster_InThatOrder_WithTheirEntriesAndScopes()
    {
        var vm = new WhatsNewViewModel(
            [R("1.0.5", E("fix", "Grid no longer flickers", "grid"), E("feat", "Ctrl+click opens a view", "editor"), E("perf", "Faster tree"), E("feat", "Rebindable keys"))],
            "o/r", from: null);

        Assert.Equal(["New", "Fixed", "Faster"], vm.Groups.Select(g => g.Title));
        var added = vm.Groups[0].Items;
        Assert.Equal(["Ctrl+click opens a view", "Rebindable keys"], added.Select(i => i.Text));
        Assert.Equal("editor", added[0].Scope);
        Assert.Null(added[1].Scope);
        Assert.False(added[1].HasScope);
        Assert.Equal("grid", vm.Groups[1].Items[0].Scope);
    }

    [Fact]
    public void EmptyGroups_AreHidden()
    {
        var vm = new WhatsNewViewModel([R("1.0.5", E("fix", "A"), E("fix", "B"))], "o/r", from: null);

        var group = Assert.Single(vm.Groups);
        Assert.Equal("Fixed", group.Title);
        Assert.Equal(2, group.Items.Count);
        Assert.True(vm.HasEntries);
    }

    [Fact]
    public void NoEntries_MeansNoGroupsAndHasEntriesFalse()
    {
        var vm = new WhatsNewViewModel([R("1.0.5"), R("1.0.4")], "o/r", from: "1.0.3");

        Assert.Empty(vm.Groups);
        Assert.False(vm.HasEntries);
        Assert.False(vm.HasOlder);
    }

    [Fact]
    public void Header_SingleVersion_NamesIt_SeveralVersions_NameTheLastSeenOne()
    {
        Assert.Equal("What's new in 1.0.5", new WhatsNewViewModel([R("v1.0.5", E("feat", "A"))], "o/r", from: "1.0.4").Header);
        Assert.Equal("What's new in 1.0.5", new WhatsNewViewModel([R("1.0.5", E("feat", "A"))], "o/r", from: null).Header);

        var many = new WhatsNewViewModel([R("1.0.7", E("feat", "A")), R("1.0.6", E("fix", "B")), R("1.0.5")], "o/r", from: "1.0.4");
        Assert.Equal("What's new since 1.0.4", many.Header);
    }

    [Fact]
    public void Header_SeveralVersionsWithoutAFromVersion_StaysGeneric()
    {
        var vm = new WhatsNewViewModel([R("1.0.7", E("feat", "A")), R("1.0.6")], "o/r", from: null);

        Assert.Equal("What's new", vm.Header);
    }

    [Fact]
    public void Cap_KeepsTheNewestEntries_AndCountsTheOlderOnes()
    {
        var newest = Enumerable.Range(0, WhatsNewViewModel.MaxEntries).Select(i => E("feat", $"new {i}")).ToArray();
        var vm = new WhatsNewViewModel([R("1.0.9", newest), R("1.0.8", E("fix", "old 1"), E("fix", "old 2"), E("perf", "old 3"))], "o/r", from: "1.0.1");

        Assert.Equal(WhatsNewViewModel.MaxEntries, vm.Groups.Sum(g => g.Items.Count));
        Assert.Equal(["New"], vm.Groups.Select(g => g.Title));
        Assert.True(vm.HasOlder);
        Assert.Equal("3 older changes", vm.OlderText);
        Assert.Equal("https://github.com/o/r/releases", vm.ReleasesUrl);
        Assert.True(vm.ShowOlderLink);
        Assert.False(vm.ShowOlderPlain);
    }

    [Fact]
    public void Cap_CutsInsideARelease_AndOneOlderChangeIsSingular()
    {
        var entries = Enumerable.Range(0, WhatsNewViewModel.MaxEntries + 1).Select(i => E("feat", $"e {i}")).ToArray();
        var vm = new WhatsNewViewModel([R("1.0.9", entries)], "o/r", from: null);

        Assert.Equal("1 older change", vm.OlderText);
        Assert.DoesNotContain(vm.Groups.SelectMany(g => g.Items), i => i.Text == $"e {WhatsNewViewModel.MaxEntries}");
    }

    [Fact]
    public void AtTheCap_NothingIsOlder()
    {
        var entries = Enumerable.Range(0, WhatsNewViewModel.MaxEntries).Select(i => E("feat", $"e {i}")).ToArray();
        var vm = new WhatsNewViewModel([R("1.0.9", entries)], "o/r", from: null);

        Assert.False(vm.HasOlder);
    }

    [Fact]
    public void ReleasesUrl_IsNullWithoutAValidRepository()
    {
        var vm = new WhatsNewViewModel([R("1.0.9", Enumerable.Range(0, 45).Select(i => E("feat", $"e {i}")).ToArray())], null, from: null);

        Assert.True(vm.HasOlder);
        Assert.Null(vm.ReleasesUrl);
        Assert.False(vm.ShowOlderLink);
        Assert.True(vm.ShowOlderPlain);
    }

    [Fact]
    public void Subtitle_CountsTheShownChanges()
    {
        Assert.Equal("1 change", new WhatsNewViewModel([R("1.0.5", E("feat", "A"))], "o/r", from: null).Subtitle);
        Assert.Equal("2 changes", new WhatsNewViewModel([R("1.0.5", E("feat", "A"), E("fix", "B"))], "o/r", from: null).Subtitle);
    }
}
