using System.Globalization;

namespace DbExplorer.Core.Documents;

/// <summary>
/// The cost guard of a full table Scan: a Scan reads every item and is billed for it, so a big table asks first. Pure
/// functions, so the view model decides when to ask and the tests need no dialog.
/// </summary>
public static class ScanGuard
{
    private const long BytesPerMegabyte = 1_048_576L;

    /// <summary>One read capacity unit is one 4 KB strongly consistent read, or two eventually consistent ones: 8 KB.</summary>
    private const double BytesPerRcu = 8192.0;

    /// <summary>
    /// Whether to ask before reading. A Query is keyed and never asks. An unknown size asks nothing: AWS always reports one
    /// and DynamoDB Local reports 0, so a missing size is not a reason to nag.
    /// </summary>
    public static bool NeedsConfirmation(DocumentMode mode, long? tableSizeBytes, int thresholdMegabytes) =>
        mode == DocumentMode.Scan
        && tableSizeBytes is { } size
        && size > thresholdMegabytes * BytesPerMegabyte;

    /// <summary>
    /// Read units of a full eventually consistent Scan. The spec says 4 KB, but an eventually consistent read of 4 KB costs
    /// half a unit and the spec's own example (4.2 GB, about 540,000 RCU) matches 8 KB.
    /// </summary>
    public static long EstimateRcu(long sizeBytes) => (long)Math.Ceiling(sizeBytes / BytesPerRcu);

    /// <summary>The text of the confirmation dialog; <paramref name="index"/> names the index scanned, null for the table.</summary>
    public static string ConfirmMessage(string table, long sizeBytes, string? index = null) =>
        (index is null ? $"Scan the whole table \"{table}\"?" : $"Scan the whole index \"{index}\" of table \"{table}\"?")
        + $" It is about {FormatBytes(sizeBytes)}, a full Scan reads about "
        + $"{FormatRcu(EstimateRcu(sizeBytes))} read capacity units (RCU) and is billed on provisioned or on-demand tables. "
        + "A Query on a key is cheaper.";

    /// <summary>Binary units under their usual short names, one decimal: <c>4.2 GB</c>. Bytes stay whole.</summary>
    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0
            ? $"{bytes.ToString(CultureInfo.InvariantCulture)} B"
            : $"{value.ToString("F1", CultureInfo.InvariantCulture)} {units[unit]}";
    }

    /// <summary>Two significant digits ("about"), thousands separated by a comma whatever the user's locale.</summary>
    private static string FormatRcu(long rcu)
    {
        var digits = rcu <= 0 ? 1 : (int)Math.Floor(Math.Log10(rcu)) + 1;
        if (digits > 2)
        {
            var step = (long)Math.Pow(10, digits - 2);
            rcu = (long)Math.Round(rcu / (double)step, MidpointRounding.AwayFromZero) * step;
        }
        return rcu.ToString("N0", CultureInfo.InvariantCulture);
    }
}
