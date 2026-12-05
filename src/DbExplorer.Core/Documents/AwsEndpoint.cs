using System.Net;

namespace DbExplorer.Core.Documents;

/// <summary>Result of <see cref="AwsEndpoint.Check"/>: the normalised URL, or why the text is not usable, plus advice.</summary>
public sealed record AwsEndpointCheck(string? Url, string? Error, string? Note, string? Warning);

/// <summary>Validates and normalises the custom endpoint typed for an AWS connection (emulator, VPC endpoint).</summary>
public static class AwsEndpoint
{
    public const string LocalhostNote =
        "\"localhost\" made every first call about 2 seconds slower on Docker Desktop (IPv6); using 127.0.0.1.";

    public const string FormatError =
        "The endpoint must be a URL that starts with http:// or https://, e.g. http://127.0.0.1:8000.";

    public const string PlainHttpWarning =
        "Traffic to this endpoint is not encrypted: use https unless it is a local emulator.";

    public static AwsEndpointCheck Check(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return new AwsEndpointCheck(null, null, null, null);

        // "localhost:8000" parses as an absolute Uri with scheme "localhost": the scheme test rejects it.
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
            return new AwsEndpointCheck(null, FormatError, null, null);

        string? note = null;
        var host = uri.Host;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            host = "127.0.0.1";
            note = LocalhostNote;
        }

        var url = $"{uri.Scheme}://{host}";
        if (!uri.IsDefaultPort)
            url += ":" + uri.Port;
        url += uri.AbsolutePath.TrimEnd('/');

        var warning = uri.Scheme == Uri.UriSchemeHttp && !IsLoopback(uri) ? PlainHttpWarning : null;
        return new AwsEndpointCheck(url, null, note, warning);
    }

    /// <summary>True for 127.0.0.0/8, ::1, localhost and LocalStack's localhost.localstack.cloud names.</summary>
    public static bool IsLoopback(Uri uri)
    {
        if (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            return true;
        // LocalStack's DNS resolves these to 127.0.0.1; suffix match only, no lookup (start-up and test hygiene).
        if (string.Equals(uri.Host, "localhost.localstack.cloud", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".localhost.localstack.cloud", StringComparison.OrdinalIgnoreCase))
            return true;
        return IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip);
    }
}
