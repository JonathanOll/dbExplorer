using System.Globalization;
using System.Text.RegularExpressions;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Scripting;

/// <summary>How the text typed for a parameter is sent. <see cref="Auto"/> reads it (<see cref="ParameterValues.Infer"/>).</summary>
public enum ParameterType { Auto, Text, Integer, Decimal, Boolean, DateTime, Null }

/// <summary>What the user gave for one parameter: the text as typed and how to read it.</summary>
public sealed record ParameterValue(string Text, ParameterType Type = ParameterType.Auto);

/// <summary>Turns the text of a parameter into the value bound to the command.</summary>
public static partial class ParameterValues
{
    [GeneratedRegex(@"^[+-]?\d+$")]
    private static partial Regex IntegerText();

    [GeneratedRegex(@"^[+-]?(\d+\.\d*|\.\d+|\d+)([eE][+-]?\d+)?$")]
    private static partial Regex DecimalText();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?)?$")]
    private static partial Regex IsoDateText();

    private static readonly string[] DateFormats =
    [
        "yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
    ];

    /// <summary>
    /// What <see cref="ParameterType.Auto"/> makes of <paramref name="text"/>: an integer, a decimal, true / false, an ISO
    /// date, else text (an empty text stays an empty text: NULL is chosen, never guessed). A number with a leading zero
    /// (a code, a zip) stays text. SQLite keeps dates as text: it stores them as text and compares them as such.
    /// </summary>
    public static ParameterType Infer(string text, DbKind kind)
    {
        var t = text.Trim();
        if (t.Length == 0) return ParameterType.Text;
        if (IntegerText().IsMatch(t))
            return HasLeadingZero(t) || !long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _)
                ? DecimalOrText(t) : ParameterType.Integer;
        if (DecimalText().IsMatch(t)) return HasLeadingZero(t) ? ParameterType.Text : ParameterType.Decimal;
        if (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t.Equals("false", StringComparison.OrdinalIgnoreCase))
            return ParameterType.Boolean;
        if (kind != DbKind.Sqlite && IsoDateText().IsMatch(t) && TryDate(t, out _)) return ParameterType.DateTime;
        return ParameterType.Text;
    }

    private static ParameterType DecimalOrText(string t) => HasLeadingZero(t) ? ParameterType.Text : ParameterType.Decimal;

    private static bool HasLeadingZero(string t)
    {
        var digits = t.TrimStart('+', '-');
        return digits.Length > 1 && digits[0] == '0' && digits[1] != '.';
    }

    /// <summary>The type <paramref name="value"/> is sent as: its own, or the inferred one for Auto.</summary>
    public static ParameterType Effective(ParameterValue value, DbKind kind) =>
        value.Type == ParameterType.Auto ? Infer(value.Text, kind) : value.Type;

    /// <summary>
    /// The value to bind (<see cref="DBNull.Value"/> for NULL), or false with the reason in <paramref name="error"/> when the
    /// text is not of the chosen type.
    /// </summary>
    public static bool TryConvert(ParameterValue value, DbKind kind, out object converted, out string? error)
    {
        error = null;
        converted = DBNull.Value;
        var t = value.Text.Trim();
        switch (Effective(value, kind))
        {
            case ParameterType.Null:
                return true;
            case ParameterType.Text:
                converted = value.Text;   // as typed: spaces are part of a text
                return true;
            case ParameterType.Integer:
                if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) { converted = l; return true; }
                error = "Not an integer";
                return false;
            case ParameterType.Decimal:
                if (decimal.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var m)) { converted = m; return true; }
                if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) { converted = d; return true; }
                error = "Not a number (use a dot for decimals)";
                return false;
            case ParameterType.Boolean:
                if (TryBoolean(t, out var b)) { converted = b; return true; }
                error = "Not true or false";
                return false;
            case ParameterType.DateTime:
                if (TryDate(t, out var dt)) { converted = dt; return true; }
                error = "Not a date (yyyy-mm-dd hh:mm:ss)";
                return false;
            default:
                converted = value.Text;
                return true;
        }
    }

    private static bool TryBoolean(string t, out bool b)
    {
        switch (t.ToLowerInvariant())
        {
            case "true" or "1" or "yes" or "y" or "on": b = true; return true;
            case "false" or "0" or "no" or "n" or "off": b = false; return true;
            default: b = false; return false;
        }
    }

    private static bool TryDate(string t, out DateTime dt) =>
        DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt)
        || DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt);
}
