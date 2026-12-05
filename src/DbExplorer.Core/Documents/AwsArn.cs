using System.Text.RegularExpressions;

namespace DbExplorer.Core.Documents;

/// <summary>An IAM role ARN, parsed without any network call.</summary>
public readonly partial record struct AwsArn(string Partition, string Account, string RolePath)
{
    [GeneratedRegex(@"^arn:(aws|aws-cn|aws-us-gov):iam::(\d{12}):role/([A-Za-z0-9+=,.@_\-]+(?:/[A-Za-z0-9+=,.@_\-]+)*)\z")]
    private static partial Regex RoleRegex();

    /// <summary><c>arn:&lt;partition&gt;:iam::&lt;12 digits&gt;:role/&lt;path/name&gt;</c>; the text is trimmed first.</summary>
    public static bool TryParseRole(string? text, out AwsArn arn)
    {
        arn = default;
        var m = RoleRegex().Match(text?.Trim() ?? "");
        if (!m.Success) return false;
        arn = new AwsArn(m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
        return true;
    }

    /// <summary>The inline validation text for a Role ARN that does not parse.</summary>
    public static string InvalidMessage(string? text) =>
        $"The role ARN \"{text?.Trim()}\" is not valid: expected arn:aws:iam::123456789012:role/name.";
}
