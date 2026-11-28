using System.Globalization;

namespace DbExplorer.App.ViewModels;

/// <summary>One line of the failed statement shown in the error card: the error token is split out so it can be marked.</summary>
/// <param name="Number">The 1-based line in the script, as text for the gutter.</param>
public sealed record ErrorPreviewLine(string Number, string Before, string Token, string After, bool IsError);

/// <summary>Builds the few lines of a failed statement the error card shows around the error.</summary>
public static class ErrorPreview
{
    /// <summary>Lines shown before and after the error line.</summary>
    public const int Context = 2;

    /// <summary>Lines shown when the engine gave no position.</summary>
    public const int NoPositionLines = 5;

    private const int MaxBefore = 60;
    private const int MaxLine = 160;

    /// <summary>1-based line and column of <paramref name="offset"/> in <paramref name="text"/> (a tab counts as one column).</summary>
    public static (int Line, int Column) LineColumn(string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < offset; i++)
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        return (line, offset - lineStart + 1);
    }

    /// <summary>
    /// The script lines of the statement <c>[start, end)</c> around the error <c>[errorStart, errorEnd)</c>; the first lines of the
    /// statement when there is no error position.
    /// </summary>
    public static IReadOnlyList<ErrorPreviewLine> Build(string script, int start, int end, int? errorStart, int? errorEnd)
    {
        start = Math.Clamp(start, 0, script.Length);
        end = Math.Clamp(end, start, script.Length);
        if (end <= start) return [];
        var lines = Lines(script, start, end);
        int first, last;
        var errorLine = -1;
        if (errorStart is { } es)
        {
            errorLine = lines.FindLastIndex(l => l.From <= es);
            first = Math.Max(0, errorLine - Context);
            last = Math.Min(lines.Count - 1, errorLine + Context);
        }
        else
        {
            first = 0;
            last = Math.Min(lines.Count, NoPositionLines) - 1;
        }

        var startLine = LineColumn(script, lines[0].From).Line;
        var result = new List<ErrorPreviewLine>();
        for (var i = first; i <= last; i++)
        {
            var (from, to) = lines[i];
            var number = (startLine + i).ToString(CultureInfo.InvariantCulture);
            if (i == errorLine && errorStart is { } a)
            {
                var tokenEnd = Math.Clamp(errorEnd ?? a, a, to);
                var before = Show(script[from..a]);
                if (before.Length > MaxBefore) before = "…" + before[^MaxBefore..];
                result.Add(new ErrorPreviewLine(number, before, Show(script[a..tokenEnd]), Cut(Show(script[tokenEnd..to])), true));
            }
            else
            {
                result.Add(new ErrorPreviewLine(number, Cut(Show(script[from..to])), "", "", false));
            }
        }
        return result;
    }

    // The lines that hold part of [start, end), each clipped to the statement and without its line break.
    private static List<(int From, int To)> Lines(string script, int start, int end)
    {
        var lines = new List<(int, int)>();
        var from = start;
        while (true)
        {
            var eol = script.IndexOf('\n', from, end - from);
            var to = eol < 0 ? end : eol;
            var clipped = to > from && script[to - 1] == '\r' ? to - 1 : to;
            lines.Add((from, clipped));
            if (eol < 0 || eol + 1 >= end) break;
            from = eol + 1;
        }
        // The statement may end with blank lines: they say nothing.
        while (lines.Count > 1 && string.IsNullOrWhiteSpace(script[lines[^1].Item1..lines[^1].Item2])) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    private static string Show(string text) => text.Replace("\t", "    ", StringComparison.Ordinal);

    private static string Cut(string text) => text.Length > MaxLine ? text[..MaxLine] + "…" : text;
}
