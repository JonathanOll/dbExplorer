using System.Diagnostics;
using DbExplorer.Core.Config;
using DbExplorer.Core.Model;

namespace DbExplorer.App.Tests;

/// <summary>
/// Launches the real exe with the start-up trace on, a DynamoDB connection in the config, and checks that the AWS SDK is not
/// loaded by the first frame (nor once idle). Windows only: it opens a real window for a few seconds.
/// </summary>
public class StartupAssembliesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbx-startup-asm-" + Guid.NewGuid().ToString("N"));

    public StartupAssembliesTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* the killed process may still hold a file */ }
    }

    [Fact]
    public void FirstFrame_LoadsNoAwsSdk_WithADynamoDbConnectionInTheConfig()
    {
        if (!OperatingSystem.IsWindows()) return;

        var dbeaver = Path.Combine(_dir, "dbeaver");
        Directory.CreateDirectory(dbeaver);
        var dynamo = new ConnectionConfig(Guid.NewGuid(), "Dynamo local", DbKind.DynamoDb, null, null, null, "", null, null,
            false, false, true)
        {
            Aws = new AwsConfig("", AwsAuthKind.Local, null, "http://127.0.0.1:1"),
        };
        var sqlite = new ConnectionConfig(Guid.NewGuid(), "Local file", DbKind.Sqlite, null, null, null,
            Path.Combine(_dir, "local.db"), null, null, false, false, false);
        new ConfigStore(Path.Combine(_dir, "config.json"), new DpapiSecretProtector())
            .Save(new AppConfig([], [dynamo, sqlite], new Dictionary<Guid, Dictionary<string, string[]>>()));

        var trace = Path.Combine(_dir, "trace.txt");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "DbExplorer.exe"))
        {
            UseShellExecute = false,
            ArgumentList = { "--data-dir", _dir, "--dbeaver-dir", dbeaver, "--no-update-check" },
            Environment = { ["DBEXPLORER_STARTUP_TRACE"] = trace },
        };

        string[] lines;
        using (var process = Process.Start(start)!)
        {
            try
            {
                lines = WaitForTrace(trace, process, TimeSpan.FromSeconds(60));
            }
            finally
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { /* already exited */ }
                process.WaitForExit(10_000);
            }
        }

        foreach (var when in new[] { "assemblies@first-frame", "assemblies@interactive" })
        {
            var line = Assert.Single(lines, l => l.StartsWith(when + "\t", StringComparison.Ordinal));
            var names = line[(line.IndexOf('\t') + 1)..].Split(',');
            Assert.Contains("Avalonia.Base", names);
            Assert.DoesNotContain(names, n => n.StartsWith("AWSSDK.", StringComparison.Ordinal));
        }
    }

    // The app writes the whole trace in one go, about half a second after it is idle.
    private static string[] WaitForTrace(string file, Process process, TimeSpan limit)
    {
        var deadline = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < deadline)
        {
            if (File.Exists(file))
            {
                try
                {
                    var lines = File.ReadAllLines(file);
                    if (lines.Any(l => l.StartsWith("assemblies@interactive", StringComparison.Ordinal)))
                        return lines;
                }
                catch (IOException) { /* still being written */ }
            }

            if (process.HasExited)
                throw new InvalidOperationException($"DbExplorer.exe exited early with code {process.ExitCode}.");
            Thread.Sleep(100);
        }

        throw new TimeoutException("No start-up trace with an \"assemblies@interactive\" line within " + limit + ".");
    }
}
