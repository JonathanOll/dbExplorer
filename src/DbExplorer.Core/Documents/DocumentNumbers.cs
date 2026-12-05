using System.Globalization;
using System.Text.RegularExpressions;

namespace DbExplorer.Core.Documents;

/// <summary>
/// The one lexical rule for a DynamoDB number typed by a person. It is conservative (the server stays the judge) and it
/// never rewrites a number: there is no normalisation, a text goes out exactly as it came in.
/// </summary>
public static class DocumentNumbers
{
    public const int MaxSignificantDigits = 38;
    public const int MinExponent = -130;
    public const int MaxExponent = 125;

    // [0-9] and \z, not \d and $: \d matches other scripts' digits and $ matches before a trailing newline, and
    // DocumentValueFormat.ToJson throws on a DocNumber text that is not a plain number.
    private static readonly Regex Pattern = new(
        @"^-?(?<int>[0-9]+)(\.(?<frac>[0-9]+))?([eE](?<exp>[+-]?[0-9]+))?\z", RegexOptions.CultureInvariant);

    /// <summary>Plain number text,at most 38 significant digits, magnitude within 1E-130 .. 9.99E+125.</summary>
    public static bool IsValid(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var m = Pattern.Match(text);
        if (!m.Success) return false;

        var intPart = m.Groups["int"].Value.TrimStart('0');
        var frac = m.Groups["frac"].Value;
        var digits = (intPart + frac).Trim('0');   // a trailing zero is not a significant digit once normalised
        if (digits.Length == 0) return true;       // zero: any exponent is harmless
        if (digits.Length > MaxSignificantDigits) return false;

        var expRaw = m.Groups["exp"].Value;
        var expDigits = expRaw.TrimStart('+', '-').TrimStart('0');
        if (expDigits.Length > 6) return false;
        long exp = expDigits.Length == 0 ? 0 : long.Parse(expDigits, CultureInfo.InvariantCulture);
        if (expRaw.StartsWith('-')) exp = -exp;

        long adjusted;
        if (intPart.Length > 0) adjusted = intPart.Length - 1 + exp;
        else
        {
            var lead = 0;
            while (frac[lead] == '0') lead++;
            adjusted = -(lead + 1) + exp;
        }
        return adjusted >= MinExponent && adjusted <= MaxExponent;
    }
}
