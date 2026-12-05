namespace DbExplorer.Core.Scripting;

/// <summary>
/// A line-by-line syntax colourer: the editor's colouring cache only needs the state at each line end, so it works with any
/// language that can express its open string / comment / quoted name as a <see cref="SqlLineState"/>.
/// </summary>
public interface ILineHighlighter
{
    /// <summary>Colours one line (without its line break) and returns the state the next line starts in.</summary>
    /// <param name="spans">Receives the spans in order; null only computes the state.</param>
    /// <param name="languageAfter">Looks past the line for a body language (SQL only); other languages ignore it.</param>
    SqlLineState Highlight(ReadOnlySpan<char> line, SqlLineState state, List<SqlSyntaxSpan>? spans, SqlBodyLanguage? languageAfter = null);
}
