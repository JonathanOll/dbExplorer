using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class AwsSettingsTests
{
    [Theory]
    [InlineData("http://LOCALHOST:8000/", "http://127.0.0.1:8000", null, true, false)]
    [InlineData("http://localhost", "http://127.0.0.1", null, true, false)]
    [InlineData("https://localhost:4566/path/", "https://127.0.0.1:4566/path", null, true, false)]
    [InlineData("localhost:8000", null, "error", false, false)]
    [InlineData("ftp://x", null, "error", false, false)]
    [InlineData("  ", null, null, false, false)]
    [InlineData("http://localhost.example.com", "http://localhost.example.com", null, false, true)]
    [InlineData("http://[::1]:8000", "http://[::1]:8000", null, false, false)]
    [InlineData("http://10.0.0.5:8000", "http://10.0.0.5:8000", null, false, true)]
    [InlineData("https://dynamodb.eu-west-3.amazonaws.com", "https://dynamodb.eu-west-3.amazonaws.com", null, false, false)]
    public void Check_Endpoints(string input, string? url, string? error, bool note, bool warning)
    {
        var check = AwsEndpoint.Check(input);

        Assert.Equal(url, check.Url);
        Assert.Equal(error is null ? null : AwsEndpoint.FormatError, check.Error);
        Assert.Equal(note ? AwsEndpoint.LocalhostNote : null, check.Note);
        Assert.Equal(warning ? AwsEndpoint.PlainHttpWarning : null, check.Warning);
    }

    [Fact]
    public void Check_Null_IsBlank()
    {
        var check = AwsEndpoint.Check(null);

        Assert.Equal(new AwsEndpointCheck(null, null, null, null), check);
    }

    [Theory]
    [InlineData("http://127.0.0.1", true)]
    [InlineData("http://127.5.6.7", true)]
    [InlineData("http://[::1]", true)]
    [InlineData("http://localhost", true)]
    [InlineData("http://LocalHost", true)]
    [InlineData("http://10.0.0.5", false)]
    [InlineData("http://localhost.example.com", false)]
    public void IsLoopback_Hosts(string url, bool expected)
    {
        Assert.Equal(expected, AwsEndpoint.IsLoopback(new Uri(url)));
    }

    [Fact]
    public void Regions_HaveTheUsualOnes()
    {
        Assert.Contains("us-east-1", AwsRegions.All);
        Assert.Contains("eu-west-3", AwsRegions.All);
        Assert.Equal(AwsRegions.All.Count, AwsRegions.All.Distinct().Count());
        Assert.Equal(AwsRegions.All.OrderBy(r => r, StringComparer.Ordinal), AwsRegions.All);
        Assert.Equal("us-east-1", AwsRegions.LocalSigningRegion);
    }

    [Fact]
    public void ProfileFiles_ReadNamesAndRegions()
    {
        using var dir = new TempDir();
        var config = dir.Write("config",
            "[default]\nregion=us-east-1\n[profile dev-sso]\nsso_session = s\nregion = eu-west-3\n[sso-session s]\nsso_region = eu-west-3\n");
        var credentials = dir.Write("credentials",
            "[ci]\naws_access_key_id = AKIA...\naws_secret_access_key = x\n");

        var profiles = AwsProfileFiles.Read(config, credentials);

        Assert.Equal(
            new[] { ("default", "us-east-1"), ("ci", (string?)null), ("dev-sso", "eu-west-3") },
            profiles.Select(p => (p.Name, p.Region)).ToArray());
    }

    [Fact]
    public void ProfileFiles_SkipCommentsAndIgnoredSections_AndMergeDuplicates()
    {
        using var dir = new TempDir();
        var config = dir.Write("config",
            "# note\n; other\n[services s3]\nregion = nowhere\n[profile Beta]\nregion = eu-west-1\n[profile alpha]\n; region = x\n");
        var credentials = dir.Write("credentials", "[alpha]\nk = v\n[default]\nk = v\n[Beta]\nk = v\n");

        var profiles = AwsProfileFiles.Read(config, credentials);

        Assert.Equal(new[] { "default", "alpha", "Beta" }, profiles.Select(p => p.Name).ToArray());
        Assert.Null(profiles.Single(p => p.Name == "alpha").Region);
        Assert.Equal("eu-west-1", profiles.Single(p => p.Name == "Beta").Region);
    }

    [Fact]
    public void ProfileFiles_MissingFiles_AreEmpty()
    {
        using var dir = new TempDir();

        var profiles = AwsProfileFiles.Read(Path.Combine(dir.Path, "nope"), Path.Combine(dir.Path, "nope2"));

        Assert.Empty(profiles);
    }

    [Fact]
    public void ProfileFiles_UnreadablePath_IsEmpty()
    {
        using var dir = new TempDir();

        // A directory where a file is expected raises an I/O error: swallowed.
        Assert.Empty(AwsProfileFiles.Read(dir.Path, dir.Path));
    }

    private sealed class TempDir : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dbx-aws-" + Guid.NewGuid().ToString("N"));

        public TempDir() => Directory.CreateDirectory(Path);

        public string Write(string name, string text)
        {
            var file = System.IO.Path.Combine(Path, name);
            File.WriteAllText(file, text);
            return file;
        }

        public void Dispose()
        {
            try { Directory.Delete(Path, true); } catch (IOException) { }
        }
    }
}
