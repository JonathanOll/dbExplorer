using DbExplorer.App.Claude;

namespace DbExplorer.App.Tests;

/// <summary>The command line the MCP server gives the app it starts.</summary>
public class McpModeTests
{
    [Theory]
    [InlineData("--data-dir", "--data-dir")]
    [InlineData(@"C:\Data", @"C:\Data")]
    [InlineData(@"C:\My Data", "\"C:\\My Data\"")]
    [InlineData(@"C:\My Data\", "\"C:\\My Data\\\\\"")]   // the trailing backslash must not eat the closing quote
    [InlineData("say \"hi\"", "\"say \\\"hi\\\"\"")]
    [InlineData("", "\"\"")]
    public void Quote_IsReadBackByTheCommandLineParser(string argument, string expected)
    {
        Assert.Equal(expected, McpMode.Quote(argument));
    }
}
