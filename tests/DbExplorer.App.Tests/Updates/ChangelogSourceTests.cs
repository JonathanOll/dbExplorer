using System.Text;
using DbExplorer.App.Updates;

namespace DbExplorer.App.Tests.Updates;

public class ChangelogSourceTests
{
    [Fact]
    public void Read_ParsesAStream()
    {
        const string json = """[{ "version": "1.0.2", "date": "2026-12-01", "entries": [{ "kind": "feat", "scope": "grid", "text": "Fit column" }] }]""";
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

        var release = Assert.Single(ChangelogSource.Read(stream));

        Assert.Equal("1.0.2", release.Version);
        Assert.Equal("Fit column", Assert.Single(release.Entries).Text);
    }

    [Fact]
    public void Read_NoStreamOrGarbage_IsEmpty()
    {
        Assert.Empty(ChangelogSource.Read(null));
        using var garbage = new MemoryStream(Encoding.UTF8.GetBytes("not json {"));
        Assert.Empty(ChangelogSource.Read(garbage));
    }

    [Fact]
    public void Load_AnAssemblyWithoutTheResource_IsEmpty()
    {
        Assert.Empty(ChangelogSource.Load(typeof(ChangelogSourceTests).Assembly));
    }
}
