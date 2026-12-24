namespace DbExplorer.Core.Scripting;

/// <summary>
/// Action files used to be saved among the scripts: they move to the test sets, keeping their sub-folders. Nothing is
/// overwritten; a file that cannot move stays where it is.
/// </summary>
public static class TestSetMigration
{
    /// <summary>Moves every action file of <paramref name="scripts"/>; returns what moved and, in words, what did not.</summary>
    public static (int Moved, IReadOnlyList<string> Problems) Run(string scripts, string testSets)
    {
        var problems = new List<string>();
        var moved = 0;
        List<string> files;
        try
        {
            if (!Directory.Exists(scripts)) return (0, problems);
            files = Directory.EnumerateFiles(scripts, "*", new EnumerationOptions { RecurseSubdirectories = true })
                .Where(ActionSheetFile.IsActionFile).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (0, [$"{scripts}: {e.Message}"]);
        }
        foreach (var file in files)
        {
            var target = Path.Combine(testSets, Path.GetRelativePath(scripts, file));
            try
            {
                if (File.Exists(target))
                {
                    problems.Add($"{Path.GetFileName(file)} stays in the scripts folder: a test set of that name already exists.");
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target);
                moved++;
                RemoveEmptied(Path.GetDirectoryName(file)!, scripts);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                problems.Add($"{Path.GetFileName(file)} could not be moved: {e.Message}");
            }
        }
        return (moved, problems);
    }

    /// <summary>Where a remembered path is now: an action file gone from the scripts and present in the test sets.</summary>
    public static string Relocate(string path, string scripts, string testSets)
    {
        if (!ActionSheetFile.IsActionFile(path) || File.Exists(path)) return path;
        var relative = Path.GetRelativePath(scripts, path);
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) return path;
        var moved = Path.Combine(testSets, relative);
        return File.Exists(moved) ? moved : path;
    }

    // Only the folders the move left with nothing in them.
    private static void RemoveEmptied(string folder, string root)
    {
        for (var dir = folder;
             dir.Length > root.Length && !Directory.EnumerateFileSystemEntries(dir).Any();
             dir = Path.GetDirectoryName(dir)!)
            Directory.Delete(dir);
    }
}
