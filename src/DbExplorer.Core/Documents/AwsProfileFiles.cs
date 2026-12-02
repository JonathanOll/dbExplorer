namespace DbExplorer.Core.Documents;

/// <summary>A named AWS profile and its region when the config file gives one.</summary>
public sealed record AwsProfileInfo(string Name, string? Region);

/// <summary>
/// Lists the profiles of the shared AWS config and credentials files for a drop-down. Only names and regions are
/// read into the result: keys and tokens never leave the line parser.
/// </summary>
public static class AwsProfileFiles
{
    public static IReadOnlyList<AwsProfileInfo> Read(string? configPath = null, string? credentialsPath = null)
    {
        var regions = new Dictionary<string, string?>(StringComparer.Ordinal);

        Scan(configPath ?? DefaultPath("AWS_CONFIG_FILE", "config"), isConfig: true, regions);
        Scan(credentialsPath ?? DefaultPath("AWS_SHARED_CREDENTIALS_FILE", "credentials"), isConfig: false, regions);

        return regions
            .Select(p => new AwsProfileInfo(p.Key, p.Value))
            .OrderBy(p => p.Name == "default" ? 0 : 1)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static string DefaultPath(string variable, string file)
    {
        var fromEnv = Environment.GetEnvironmentVariable(variable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return fromEnv;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".aws", file);
    }

    private static void Scan(string path, bool isConfig, Dictionary<string, string?> profiles)
    {
        string[] lines;
        try
        {
            if (!File.Exists(path))
                return;
            lines = File.ReadAllLines(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return; // the drop-down is a convenience: a locked or unreadable file just shows no profiles
        }

        string? current = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
                continue;

            if (line[0] == '[')
            {
                var end = line.IndexOf(']');
                current = end > 0 ? SectionToProfile(line[1..end].Trim(), isConfig) : null;
                if (current is not null)
                    profiles.TryAdd(current, null);
                continue;
            }

            // Regions only come from the config file; credentials files hold keys we must not touch.
            if (current is null || !isConfig)
                continue;
            var eq = line.IndexOf('=');
            if (eq <= 0 || line[..eq].Trim() != "region")
                continue;
            var value = line[(eq + 1)..].Trim();
            if (value.Length > 0)
                profiles[current] = value;
        }
    }

    private static string? SectionToProfile(string section, bool isConfig)
    {
        if (!isConfig)
            return section.Length > 0 ? section : null;
        if (section == "default")
            return "default";
        const string prefix = "profile";
        if (section.Length > prefix.Length && section.StartsWith(prefix, StringComparison.Ordinal) && char.IsWhiteSpace(section[prefix.Length]))
        {
            var name = section[prefix.Length..].Trim();
            return name.Length > 0 ? name : null;
        }
        return null; // [sso-session x], [services x], ...
    }
}
