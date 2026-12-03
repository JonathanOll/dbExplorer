using System.Text.Json;
using System.Text.Json.Serialization;
using DbExplorer.Core.Config;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

/// <summary>
/// The files read at start-up use source-generated serialization (reflection cost about 75 ms of the launch). These tests
/// pin it to what the reflection serializer did, above all for files that lack properties (older versions).
/// </summary>
public class StartupJsonTests
{
    private static readonly JsonSerializerOptions Reflection = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private const string Connection =
        """{"Id":"7d0f0b0e-0000-0000-0000-000000000001","Name":"a","Kind":"sqlite","Database":"a.db"}""";

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"Folders":[],"Connections":[],"VirtualKeys":{}}""")]
    [InlineData("""{"Settings":{},"Export":{},"Format":{}}""")]
    [InlineData("""{"Settings":{"Appearance":{},"Editor":{},"Results":{}},"Export":{"Copy":{}}}""")]
    [InlineData("""{"Settings":{}}""")]
    [InlineData("""{"Settings":{"Data":{}}}""")]
    [InlineData("""{"Settings":{"Data":{"ScanConfirmMegabytes":250}}}""")]
    [InlineData("""{"Connections":[""" + Connection + """],"Groups":[],"RecentCommands":["a"]}""")]
    [InlineData("""{"AutoUpdateCheck":false,"ShowFolders":false,"QuickOpenHidden":"Views, Columns","Format":{"IndentSize":2}}""")]
    [InlineData("""{"Connections":[{"Id":"7d0f0b0e-0000-0000-0000-000000000001","Name":"a","Kind":"Postgres","Database":"d","Tls":{}}]}""")]
    [InlineData("""{"Connections":[{"Id":"7d0f0b0e-0000-0000-0000-000000000002","Name":"d","Kind":"DynamoDb","Database":"eu-west-3","Aws":{}}]}""")]
    [InlineData("""{"Connections":[{"Id":"7d0f0b0e-0000-0000-0000-000000000002","Name":"d","Kind":"DynamoDb","Database":"eu-west-3","Aws":{"Region":"eu-west-3","Auth":"Local","Endpoint":"http://127.0.0.1:8000"}}]}""")]
    [InlineData("""{"Settings":null,"RecentCommands":null,"Unknown":1}""")]
    public void Config_LoadsLikeTheReflectionSerializer(string json)
    {
        var expected = JsonSerializer.Deserialize<AppConfig>(json, Reflection)!;
        var actual = JsonSerializer.Deserialize(json, ConfigJsonContext.Default.AppConfig)!;

        Assert.Equal(JsonSerializer.Serialize(expected, Reflection), JsonSerializer.Serialize(actual, Reflection));
    }

    [Fact]
    public void Config_IsWrittenLikeTheReflectionSerializer()
    {
        var config = JsonSerializer.Deserialize<AppConfig>(
            """{"Folders":["f"],"Connections":[""" + Connection + """],"VirtualKeys":{}}""", Reflection)!;
        config.Connections.Add(config.Connections[0] with
        {
            Environment = DbEnvironment.Production,
            Ssh = new SshTunnelConfig("h", 22, "u", SshAuthKind.PrivateKey, KeyFile: "k"),
        });
        config.Connections.Add(config.Connections[0] with
        {
            Kind = DbKind.DynamoDb,
            Aws = new AwsConfig("eu-west-3", AwsAuthKind.AccessKeys),
        });

        Assert.Equal(JsonSerializer.Serialize(config, Reflection),
            JsonSerializer.Serialize(config, ConfigJsonContext.Default.AppConfig));
    }

    [Fact]
    public void DataSettings_AreWrittenAndDefaultWhenAbsent()
    {
        var empty = JsonSerializer.Deserialize("""{"Settings":{}}""", ConfigJsonContext.Default.AppConfig)!;
        Assert.Equal(100, empty.Settings.Data.ScanConfirmMegabytes);
        Assert.False(empty.Settings.Data.ReloadRestoredQueries);

        var config = empty with { Settings = new() { Data = new() { ScanConfirmMegabytes = 250, ReloadRestoredQueries = true } } };
        var written = JsonSerializer.Serialize(config, ConfigJsonContext.Default.AppConfig);
        Assert.Contains("\"ScanConfirmMegabytes\": 250", written);
        Assert.Equal(JsonSerializer.Serialize(config, Reflection), written);
    }

    [Fact]
    public void SessionFiles_ReadAndWriteLikeTheReflectionSerializer()
    {
        var plain = new JsonSerializerOptions { WriteIndented = true };
        const string tabs = """{"ActiveIndex":0,"Tabs":[{"Kind":"Script","ConnectionId":"7d0f0b0e-0000-0000-0000-000000000001"}]}""";
        var session = JsonSerializer.Deserialize(tabs, SessionJsonContext.Default.SavedTabs)!;
        Assert.Equal(JsonSerializer.Serialize(JsonSerializer.Deserialize<SavedTabs>(tabs, plain), plain),
            JsonSerializer.Serialize(session, SessionJsonContext.Default.SavedTabs));

        var script = new SavedScript(Guid.NewGuid(), Guid.NewGuid(), "select 'é' -- <x>", null);
        Assert.Equal(JsonSerializer.Serialize(script),
            JsonSerializer.Serialize(script, ScriptJsonContext.Default.SavedScript));
    }
}
