using System.Text;

namespace DbExplorer.Core.Scripting;

/// <summary>Makes text from outside safe to show before it is run.</summary>
public static class VisibleText
{
    /// <summary>
    /// What is shown is what would run: line breaks the engines do not see become real ones, and characters that hide or
    /// reorder text are removed.
    /// </summary>
    public static string Clean(string text, bool keepLines)
    {
        text = text.ReplaceLineEndings("\n");
        var clean = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\n' or '\u2028' or '\u2029' or '\u0085') clean.Append(keepLines ? '\n' : ' ');
            else if (c == '\t') clean.Append(c);
            else if (char.IsControl(c)) clean.Append(' ');
            // Bidirectional controls and invisible characters ("Trojan source").
            else if (c is not (>= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E' or >= '\u2060' and <= '\u2069' or '\u061C' or '\uFEFF'))
                clean.Append(c);
        }
        return clean.ToString();
    }
}
