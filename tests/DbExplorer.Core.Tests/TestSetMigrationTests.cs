using DbExplorer.Core.Scripting;

namespace DbExplorer.Core.Tests;

public sealed class TestSetMigrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dbx-testsets").FullName;

    private string Scripts => Path.Combine(_dir, "library");
    private string Sets => Path.Combine(_dir, "testsets");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Write(string root, string relative, string text = "x")
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void ActionFiles_MoveWithTheirFolders_ScriptsStay()
    {
        var old = Write(Scripts, Path.Combine("qa", "deep", "seed.dbxactions"));
        var script = Write(Scripts, Path.Combine("qa", "q.sql"));

        var (moved, problems) = TestSetMigration.Run(Scripts, Sets);

        Assert.Equal(1, moved);
        Assert.Empty(problems);
        var now = Path.Combine(Sets, "qa", "deep", "seed.dbxactions");
        Assert.True(File.Exists(now));
        Assert.False(Directory.Exists(Path.GetDirectoryName(old)));   // emptied by the move
        Assert.True(File.Exists(script));
        Assert.Equal(now, TestSetMigration.Relocate(old, Scripts, Sets));
        Assert.Equal(script, TestSetMigration.Relocate(script, Scripts, Sets));
    }

    [Fact]
    public void AnExistingTestSet_IsNeverOverwritten()
    {
        var old = Write(Scripts, "seed.dbxactions", "old");
        var there = Write(Sets, "seed.dbxactions", "new");

        var (moved, problems) = TestSetMigration.Run(Scripts, Sets);

        Assert.Equal(0, moved);
        Assert.Contains("seed.dbxactions", Assert.Single(problems));
        Assert.Equal("old", File.ReadAllText(old));
        Assert.Equal("new", File.ReadAllText(there));
        Assert.Equal(old, TestSetMigration.Relocate(old, Scripts, Sets));
    }
}
