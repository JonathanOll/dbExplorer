using DbExplorer.Core.Updates;

namespace DbExplorer.Core.Tests.Updates;

public class ChangelogTests
{
    private static ChangelogRelease R(string version) => new(version, null, []);

    private static string[] Versions(IEnumerable<ChangelogRelease> releases) => releases.Select(r => r.Version).ToArray();

    [Fact]
    public void Parse_GoodJson_ReadsReleasesAndEntriesInOrder()
    {
        const string json = """
            [
              { "version": "1.0.49", "date": "2026-12-02", "entries": [
                  { "kind": "feat", "scope": "editor", "text": "Ctrl+click opens a view" },
                  { "kind": "fix", "scope": null, "text": "Column borders" } ] },
              { "version": "1.0.48", "date": null, "entries": [ { "kind": "perf", "scope": "grid", "text": "Faster paging" } ] }
            ]
            """;

        var releases = Changelog.Parse(json);

        Assert.Equal(["1.0.49", "1.0.48"], Versions(releases));
        Assert.Equal("2026-12-02", releases[0].Date);
        Assert.Null(releases[1].Date);
        Assert.Equal(new ChangelogEntry("feat", "editor", "Ctrl+click opens a view"), releases[0].Entries[0]);
        Assert.Equal(new ChangelogEntry("fix", null, "Column borders"), releases[0].Entries[1]);
        Assert.Equal(new ChangelogEntry("perf", "grid", "Faster paging"), Assert.Single(releases[1].Entries));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json at all")]
    [InlineData("[{ broken")]
    [InlineData("{}")]
    [InlineData("42")]
    [InlineData("\"text\"")]
    [InlineData("[1, 2, 3]")]
    [InlineData("[null]")]
    [InlineData("""[{ "version": 7, "entries": "nope" }]""")]
    public void Parse_EmptyGarbageOrWrongShape_GivesEmptyListAndNeverThrows(string? json)
    {
        Assert.Empty(Changelog.Parse(json));
    }

    [Fact]
    public void Parse_MissingFields_KeepsWhatIsUsable()
    {
        const string json = """
            [
              { "date": "2026-01-01", "entries": [ { "kind": "feat", "text": "No version, dropped" } ] },
              { "version": "1.0.2" },
              { "version": "1.0.1", "entries": [
                  { "kind": "feat", "text": "No scope" },
                  { "kind": "fix" },
                  { "text": "No kind" },
                  { "kind": "feat", "text": "  " },
                  null,
                  { "kind": "chore", "text": "Unknown kind" } ] }
            ]
            """;

        var releases = Changelog.Parse(json);

        Assert.Equal(["1.0.2", "1.0.1"], Versions(releases));
        Assert.Empty(releases[0].Entries);
        Assert.Equal(new ChangelogEntry("feat", null, "No scope"), Assert.Single(releases[1].Entries));
    }

    [Fact]
    public void Between_ReturnsSkippedVersions_LowerBoundExclusiveUpperInclusive()
    {
        var all = new[] { R("1.0.5"), R("1.0.4"), R("1.0.3"), R("1.0.2"), R("1.0.1") };

        var result = Changelog.Between(all, "1.0.2", "1.0.4");

        Assert.Equal(["1.0.4", "1.0.3"], Versions(result));
    }

    [Fact]
    public void Between_NullFrom_HasNoLowerBound()
    {
        var all = new[] { R("1.0.5"), R("1.0.4"), R("1.0.1") };

        Assert.Equal(["1.0.4", "1.0.1"], Versions(Changelog.Between(all, null, "1.0.4")));
    }

    [Fact]
    public void Between_UsesSemVerOrder_NotTextOrder()
    {
        var all = new[] { R("1.0.10"), R("1.0.9"), R("1.0.8") };

        Assert.Equal(["1.0.10"], Versions(Changelog.Between(all, "1.0.9", "1.0.10")));
        Assert.Equal(["1.0.10", "1.0.9"], Versions(Changelog.Between(all, "1.0.8", "1.0.10")));
    }

    [Fact]
    public void Between_ToleratesLeadingVAndPrerelease()
    {
        var all = new[] { R("v1.1.0"), R("1.1.0-beta.1"), R("v1.0.9") };

        // 1.1.0-beta.1 sorts before 1.1.0 but after 1.0.9.
        Assert.Equal(["v1.1.0", "1.1.0-beta.1"], Versions(Changelog.Between(all, "v1.0.9", "V1.1.0")));
        Assert.Equal(["v1.0.9"], Versions(Changelog.Between(all, null, "1.0.9")));
    }

    [Fact]
    public void Between_SkipsUnparsableVersions_AndKeepsOrder()
    {
        var all = new[] { R("1.0.3"), R("garbage"), R(""), R("1.0.2") };

        Assert.Equal(["1.0.3", "1.0.2"], Versions(Changelog.Between(all, null, "1.0.3")));
    }

    [Theory]
    [InlineData("nope", "1.0.3")]
    [InlineData("1.0.1", "nope")]
    public void Between_UnparsableBound_ForFromMeansNoLowerBound_ForToGivesNothing(string from, string to)
    {
        var all = new[] { R("1.0.3"), R("1.0.2") };

        var result = Changelog.Between(all, from, to);

        if (to == "nope") Assert.Empty(result);
        else Assert.Equal(["1.0.3", "1.0.2"], Versions(result));
    }

    [Fact]
    public void Between_FromAtOrAboveTo_IsEmpty()
    {
        var all = new[] { R("1.0.3"), R("1.0.2") };

        Assert.Empty(Changelog.Between(all, "1.0.3", "1.0.3"));
        Assert.Empty(Changelog.Between(all, "1.0.4", "1.0.3"));
    }
}
