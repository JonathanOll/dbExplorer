using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using DbExplorer.Core.Claude;
using DbExplorer.Core.Config;
using DbExplorer.Core.Tunnels;

namespace DbExplorer.App.Claude;

/// <summary>
/// <c>DbExplorer.exe --mcp</c>: the MCP server Claude Code starts, on stdin and stdout. It is the same exe, so publishing,
/// releases and updates carry it. No window and no prompt comes from this mode itself; the one thing it may do is start the
/// app, when Claude asks to open a script and the app is closed (<see cref="StartApp"/>).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class McpMode
{
    public const string Flag = "--mcp";

    public static int Run(string[] args)
    {
        if (AppPaths.CheckArguments(args) is { } problem)
        {
            Console.Error.WriteLine(problem);
            return 2;
        }

        var paths = AppPaths.Resolve(args);
        var input = Console.OpenStandardInput();
        var output = Console.OpenStandardOutput();
        Console.SetOut(TextWriter.Null);   // stdout carries the protocol and nothing else

        var protector = new DpapiSecretProtector();
        var store = new ConfigStore(paths.ConfigFile, protector);
        using var database = new ClaudeDatabase(protector, KnownHostsStore.NextTo(store.FilePath));
        var tools = new ClaudeTools(store.Load, database, protector, new ClaudeActivityLog(paths.ClaudeActivityFile),
            new ClaudeBridge.Client(ClaudeBridge.PipeName(paths.DataDir), () => StartApp(args)));
        var version = typeof(McpMode).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";
        try
        {
            ClaudeMcpServer.RunAsync(tools, input, output, version, CancellationToken.None).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"dbExplorer MCP server stopped: {e.GetType().Name}");
            return 1;
        }
    }

    /// <summary>
    /// Starts the app the way the user would, with the same data folder. Through the shell, so the app does not inherit the
    /// standard streams of the protocol: Claude Code would never see this process end while the app holds them.
    /// </summary>
    private static void StartApp(string[] args)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("The path of the executable is unknown.");
        var forwarded = args.Where(a => a != Flag).Select(Quote);
        Process.Start(new ProcessStartInfo(exe, string.Join(' ', forwarded))
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? "",
        })?.Dispose();
    }

    // One command-line argument the way CommandLineToArgvW reads it back: quotes escaped, backslashes before them doubled.
    internal static string Quote(string arg)
    {
        if (arg.Length > 0 && arg.IndexOfAny([' ', '\t', '"']) < 0) return arg;
        var text = new System.Text.StringBuilder("\"");
        var backslashes = 0;
        foreach (var c in arg)
        {
            if (c == '\\') { backslashes++; continue; }
            if (c == '"') text.Append('\\', backslashes * 2 + 1).Append('"');
            else text.Append('\\', backslashes).Append(c);
            backslashes = 0;
        }
        return text.Append('\\', backslashes * 2).Append('"').ToString();
    }
}
