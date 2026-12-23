using System.Globalization;
using System.Numerics;

namespace DbExplorer.Core.Scripting;

/// <summary>Green, red, green but only on part of the result, or nothing to judge.</summary>
public enum VerdictKind { Passed, Failed, Partial, Nothing }

/// <summary>What the rules say about one cell.</summary>
public sealed record CheckedCell(bool Passed, string Why);

/// <summary>A row and the cells a rule looked at, by column index.</summary>
public sealed record CheckedRow(object?[] Values, IReadOnlyDictionary<int, CheckedCell> Cells)
{
    public bool Passed => Cells.Values.All(c => c.Passed);
}

/// <param name="Errors">Why the verdict is red whatever the rows say: an unknown column, a wrong number of rows.</param>
/// <param name="HasRowRules">The rows are judged one by one (there is something to filter on).</param>
public sealed record CheckReport(VerdictKind Kind, string Summary, IReadOnlyList<CheckedRow> Rows, IReadOnlyList<string> Errors,
    bool HasRowRules)
{
    public int FailedCount => Rows.Count(r => !r.Passed);
}

/// <summary>
/// Judges a result against the rules of an action, locally. Numbers compare by value whatever their type (exactly; with a
/// floating point side, as doubles), a text compared with a number, date or boolean is read as one (invariant culture), and
/// two texts are equal only when identical (ordinal; ordered as numbers when both are numbers). NULL equals NULL and nothing
/// else, and has no order. What cannot be compared fails, with the reason: it never passes silently.
/// </summary>
public static class CheckEvaluator
{
    /// <summary><paramref name="set"/> is null when the run returned no result set.</summary>
    public static CheckReport Evaluate(ActionChecks checks, ResultSet? set)
    {
        if (set is null)
        {
            const string none = "No result to check";
            return new CheckReport(VerdictKind.Failed, none, [], [none + ": the SQL returned no rows and no columns."], false);
        }
        var errors = new List<string>();
        var rules = new List<(ActionCheck Rule, int Column, int Other)>();
        foreach (var rule in checks.Rules)
        {
            var column = Find(set.Columns, rule.Column, errors);
            var other = rule.OtherColumn is { } name ? Find(set.Columns, name, errors) : -1;
            if (column >= 0 && (rule.OtherColumn is null || other >= 0)) rules.Add((rule, column, other));
        }

        var rows = set.Rows.Select(values =>
        {
            var cells = new Dictionary<int, CheckedCell>();
            foreach (var (rule, column, other) in rules)
            {
                var left = At(values, column);
                var right = other >= 0 ? At(values, other) : null;
                var why = Fails(rule, left, right);
                var text = $"{rule.Describe()}\n{set.Columns[column]}: {Show(left)}" + (other >= 0 ? $"\n{set.Columns[other]}: {Show(right)}" : "")
                           + (why is null or "" ? "" : $"\n{why}");
                Mark(cells, column, why is null, text);
                if (other >= 0) Mark(cells, other, why is null, text);
            }
            return new CheckedRow(values, cells);
        }).ToList();

        var count = set.Rows.Count;
        if (checks.Rows is { } expected && !Holds(expected, count, set.Truncated))
            errors.Add($"Expected {expected.Describe()}, got {(set.Truncated ? "at least " : "")}{count}" +
                       (set.Truncated ? " (the result was cut)." : "."));

        var failed = rows.Count(r => !r.Passed);
        var partial = set.Truncated ? " (partial: the result was cut)" : "";
        var (kind, summary) =
            failed > 0 ? (VerdictKind.Failed, $"{failed} of {Count(count)} failed{partial}")
            : errors.Count > 0 ? (VerdictKind.Failed, errors[0])
            : checks.Rules.Count > 0 && count == 0 && !ExpectsNone(checks.Rows) ? (VerdictKind.Nothing, "No rows: nothing was checked")
            : set.Truncated ? (VerdictKind.Partial, $"First {Count(count)} OK{partial}")
            : checks.Rules.Count == 0 || count == 0 ? (VerdictKind.Passed, $"{Count(count)}, as expected")
            : (VerdictKind.Passed, count == 1 ? "1 row OK" : $"All {count} rows OK");
        return new CheckReport(kind, summary, rows, errors, rules.Count > 0);
    }

    private static string Count(int rows) => rows == 1 ? "1 row" : $"{rows} rows";

    // Only then is an empty result what was asked for, although no column was compared.
    private static bool ExpectsNone(ExpectRows? rows) => rows is
        { Operator: CheckOperator.Equals or CheckOperator.LessOrEqual, Value: 0 } or { Operator: CheckOperator.Less, Value: 1 };

    // A cut result has at least this many rows: the rule holds only when every larger number would do.
    private static bool Holds(ExpectRows expected, long count, bool truncated) => expected.Operator switch
    {
        CheckOperator.Equals => !truncated && count == expected.Value,
        CheckOperator.NotEquals => truncated ? count > expected.Value : count != expected.Value,
        CheckOperator.Greater => count > expected.Value,
        CheckOperator.GreaterOrEqual => count >= expected.Value,
        CheckOperator.Less => !truncated && count < expected.Value,
        CheckOperator.LessOrEqual => !truncated && count <= expected.Value,
        _ => false,
    };

    private static void Mark(Dictionary<int, CheckedCell> cells, int column, bool passed, string why)
    {
        cells[column] = !cells.TryGetValue(column, out var had) ? new CheckedCell(passed, why)
            : had.Passed == passed ? had with { Why = had.Why + "\n\n" + why }
            : had.Passed ? new CheckedCell(false, why) : had;
    }

    private static int Find(IReadOnlyList<string> columns, string name, List<string> errors)
    {
        var found = Enumerable.Range(0, columns.Count).Where(i => columns[i] == name).ToList();
        if (found.Count == 0)
            found = Enumerable.Range(0, columns.Count).Where(i => columns[i].Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 1) return found[0];
        var error = found.Count == 0 ? $"The result has no column \"{name}\"." : $"Several columns are named \"{name}\".";
        if (!errors.Contains(error)) errors.Add(error);
        return -1;
    }

    private static object? At(object?[] values, int column) => column < values.Length && values[column] is not DBNull ? values[column] : null;

    private static string Show(object? value) => value switch
    {
        null => "NULL",
        byte[] bytes => $"({bytes.Length} bytes)",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() is { Length: > 200 } s ? s[..200] + "…" : value.ToString() ?? "",
    };

    /// <summary>Null when the rule passes, else why it does not ("" when the values say it all).</summary>
    private static string? Fails(ActionCheck rule, object? left, object? right)
    {
        if (rule.Operator == CheckOperator.IsNull) return left is null ? null : "";
        if (rule.Operator == CheckOperator.NotNull) return left is not null ? null : "";
        if (rule.OtherColumn is null) right = Constant(rule.Value!);

        var equality = rule.Operator is CheckOperator.Equals or CheckOperator.NotEquals;
        if (left is null || right is null)
        {
            if (!equality) return "NULL has no order.";
            return (left is null && right is null) == (rule.Operator == CheckOperator.Equals) ? null : "";
        }

        if (equality)
        {
            if (Same(left, right, out var why) is not { } same) return why;
            return same == (rule.Operator == CheckOperator.Equals) ? null : "";
        }
        if (Order(left, right, out var reason) is not { } order) return reason;
        return (rule.Operator switch
        {
            CheckOperator.Greater => order > 0,
            CheckOperator.GreaterOrEqual => order >= 0,
            CheckOperator.Less => order < 0,
            _ => order <= 0,
        }) ? null : "";
    }

    private static object Constant(CheckValue value) => value.Kind switch
    {
        CheckValueKind.Number => Number(value.Text) ?? (object)value.Text,
        CheckValueKind.Bool => value.Text == "true",
        _ => value.Text,
    };

    private static bool? Same(object left, object right, out string why)
    {
        why = "";
        if (left is string a && right is string b) return a == b;
        if (left is byte[] x && right is byte[] y) return x.AsSpan().SequenceEqual(y);
        if (AsBool(left, right) is { } flags) return flags.Left == flags.Right;
        return Order(left, right, out why) is { } order ? order == 0 : null;
    }

    // Only when one side is a boolean; 0 / 1 and "true" / "false" read as one.
    private static (bool Left, bool Right)? AsBool(object left, object right)
    {
        if (left is not bool && right is not bool) return null;
        static bool? Read(object v) => v switch
        {
            bool b => b,
            string s when bool.TryParse(s, out var b) => b,
            _ => AsNumber(v) is { } n && (n.Equals(0m) || n.Equals(1m)) ? n.Equals(1m) : null,
        };
        return Read(left) is { } l && Read(right) is { } r ? (l, r) : null;
    }

    // A decimal, or a double for floating point types and what a decimal cannot hold.
    private static object? AsNumber(object value) => value switch
    {
        sbyte or byte or short or ushort or int or uint or long or ulong or decimal => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        float f => (double)f,
        double d => d,
        BigInteger big => big >= (BigInteger)decimal.MinValue && big <= (BigInteger)decimal.MaxValue ? (decimal)big : (double)big,
        _ => null,
    };

    private static object? Number(string text) =>
        decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
        : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f
        : null;

    private static int? Numbers(object a, object b)
    {
        if (a is decimal x && b is decimal y) return x.CompareTo(y);
        var (p, q) = (Convert.ToDouble(a, CultureInfo.InvariantCulture), Convert.ToDouble(b, CultureInfo.InvariantCulture));
        return double.IsNaN(p) || double.IsNaN(q) ? null : p.CompareTo(q);
    }

    private static int? Order(object left, object right, out string why)
    {
        why = $"Cannot compare {Kind(left)} with {Kind(right)}.";
        var (a, b) = (AsNumber(left), AsNumber(right));
        if (a is not null && b is not null) return Numbers(a, b);
        if (left is string s && right is string t)
            return Number(s) is { } m && Number(t) is { } n ? Numbers(m, n) : string.CompareOrdinal(s, t);
        if (a is not null && right is string rs) return Number(rs) is { } n ? Numbers(a, n) : null;
        if (b is not null && left is string ls) return Number(ls) is { } m ? Numbers(m, b) : null;

        if (AsDate(left, right) is { } l && AsDate(right, left) is { } r) return l.CompareTo(r);
        if (AsTime(left) is { } u && AsTime(right) is { } v && (left is not string || right is not string)) return u.CompareTo(v);
        if (AsGuid(left) is { } g && AsGuid(right) is { } h) return g.CompareTo(h);
        if (left.GetType() == right.GetType() && left is IComparable same && left is not bool) return same.CompareTo(right);
        return null;
    }

    // Moments as UTC ticks of their written value; a date without offset counts as written.
    private static DateTime? AsDate(object value, object other) => value switch
    {
        DateTime d => d,
        DateTimeOffset o => o.UtcDateTime,
        DateOnly day => day.ToDateTime(TimeOnly.MinValue),
        string s when other is DateTime or DateTimeOffset or DateOnly
                      && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            => parsed.UtcDateTime,
        _ => null,
    };

    private static TimeSpan? AsTime(object value) => value switch
    {
        TimeSpan t => t,
        TimeOnly t => t.ToTimeSpan(),
        string s when TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var t) => t,
        _ => null,
    };

    private static Guid? AsGuid(object value) => value switch
    {
        Guid g => g,
        string s when Guid.TryParse(s, out var g) => g,
        _ => null,
    };

    private static string Kind(object value) => value switch
    {
        string or char => "a text",
        bool => "a boolean",
        DateTime or DateTimeOffset or DateOnly => "a date",
        TimeSpan or TimeOnly => "a time",
        byte[] => "binary data",
        _ => AsNumber(value) is not null ? "a number" : "a " + value.GetType().Name,
    };
}
