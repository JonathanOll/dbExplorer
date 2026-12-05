using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using DbExplorer.App.Appearance;
using DbExplorer.App.Settings;
using DbExplorer.App.Views;
using DbExplorer.Core.Model;
using DbExplorer.Core.Scripting;
using Xunit.Abstractions;

namespace DbExplorer.App.Tests;

/// <summary>The SQL editor's colouring: per engine, cached line states, only what is shown is lexed.</summary>
public class SqlColorizerTests(ITestOutputHelper output) : IDisposable
{
    private readonly ScriptTabFixture _t = new();

    public void Dispose() => _t.Dispose();

    private static string Script(int lines)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < lines; i++)
            sb.Append(i % 10 == 0 ? "/* block\n" : i % 10 == 1 ? "   end */ SELECT 1;\n" : $"SELECT o.id, count(*) FROM orders o WHERE o.note = 'n{i}';\n");
        return sb.ToString();
    }

    [Fact]
    public void LineStates_FollowABlockCommentAcrossLines_AndEdits()
    {
        var doc = new TextDocument("SELECT 1\n/* open\nstill\n*/ SELECT 2");
        var c = new SqlColorizer { Kind = DbKind.Postgres };
        c.Attach(doc);
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(3).Mode);
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(4).Mode);   // the state at the start of the line

        doc.Remove(doc.GetLineByNumber(2).Offset, 2);   // the comment is gone
        Assert.Equal(SqlLineMode.Code, c.StateAt(3).Mode);

        doc.Insert(0, "/*\n");   // a new first line opens one
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(2).Mode);
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(4).Mode);
    }

    [Fact]
    public void PartiQlHighlighter_CarriesAnOpenBlockComment_AndKindGoesBackToSql()
    {
        var doc = new TextDocument("SELECT 1\n/* open\nstill\n*/ SELECT 2");
        var c = new SqlColorizer { Highlighter = DbExplorer.Core.Scripting.PartiQl.PartiQlHighlighter.Instance };
        c.Attach(doc);
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(3).Mode);
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(4).Mode);

        c.Kind = DbKind.Postgres;   // an SQL dialect again
        Assert.Equal(SqlLineMode.BlockComment, c.StateAt(3).Mode);
    }

    [Fact]
    public void PostgresBody_FollowsTheLanguageNamedAfterIt()
    {
        var doc = new TextDocument("CREATE FUNCTION f() RETURNS int AS $$\nreturn 1\n$$ LANGUAGE plpython3u;\nCREATE FUNCTION g() RETURNS int AS $$\nSELECT 1\n$$ LANGUAGE 'sql';");
        var c = new SqlColorizer { Kind = DbKind.Postgres };
        c.Attach(doc);
        Assert.Equal(new SqlLineState(SqlLineMode.DollarQuote, Tag: "$$"), c.StateAt(2));   // a Python body is a string
        Assert.Equal("$$", c.StateAt(5).Body);                                               // a SQL body is code
        Assert.Null(SqlColorizer.LanguageAfter(doc, 0, "$nope$"));
    }

    [Fact]
    public void KindChange_RelexesWithTheOtherRules()
    {
        var doc = new TextDocument("SELECT $$ a\nb $$");
        var c = new SqlColorizer { Kind = DbKind.Postgres };
        c.Attach(doc);
        Assert.Equal(SqlLineMode.DollarQuote, c.StateAt(2).Mode);
        c.Kind = DbKind.SqlServer;
        Assert.Equal(SqlLineMode.Code, c.StateAt(2).Mode);
    }

    [Fact]
    public void TenThousandLines_AnEditOnlyRelexesFromTheEditedLine()
    {
        var warm = new TextDocument(Script(100));   // JIT out of the measure
        var w = new SqlColorizer { Kind = DbKind.Postgres };
        w.Attach(warm);
        w.StateAt(warm.LineCount);
        warm.Insert(0, "x");
        w.StateAt(warm.LineCount);

        var doc = new TextDocument(Script(10_000));
        var c = new SqlColorizer { Kind = DbKind.Postgres };
        c.Attach(doc);

        var sw = Stopwatch.StartNew();
        c.StateAt(doc.LineCount);
        var cold = sw.Elapsed;
        Assert.Equal(doc.LineCount - 1, c.LinesLexed);

        // Typing on line 5000 then showing the 50 lines around it lexes those lines only.
        var before = c.LinesLexed;
        sw.Restart();
        doc.Insert(doc.GetLineByNumber(5000).Offset, "x");
        c.StateAt(5050);
        var edit = sw.Elapsed;
        Assert.Equal(50, c.LinesLexed - before);
        output.WriteLine($"cold 10k lines: {cold.TotalMilliseconds:F1} ms, edit + 50 lines: {edit.TotalMilliseconds:F3} ms");
        Assert.True(cold.TotalMilliseconds < 1000, $"cold pass took {cold.TotalMilliseconds} ms");
    }

    [AvaloniaFact]
    public async Task Editor_ColoursFromTheThemeTokens_AndOnlyTheShownLines()
    {
        var tab = await _t.NewTab(Script(10_000));
        var window = new Window { Content = new ContentControl { Content = tab }, Width = 1100, Height = 700 };
        window.Show();
        for (var i = 0; i < 3; i++) { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); }

        var view = window.GetVisualDescendants().OfType<ScriptTabView>().Single();
        var editor = view.FindControl<TextEditor>("Editor")!;
        Assert.Null(editor.SyntaxHighlighting);   // no xshd: one dialect for all engines is what this replaced
        var colorizer = editor.TextArea.TextView.LineTransformers.OfType<SqlColorizer>().Single();
        Assert.Equal(tab.Connection.Kind, colorizer.Kind);
        Assert.InRange(colorizer.LinesLexed, 1, 200);   // the first screen, not 10,000 lines

        var line = editor.TextArea.TextView.GetOrConstructVisualLine(editor.Document.GetLineByNumber(3));
        IBrush? BrushAt(int column) => line.Elements.First(e => e.RelativeTextOffset <= column && column < e.RelativeTextOffset + e.DocumentLength)
            .TextRunProperties.ForegroundBrush;
        Assert.True(view.TryFindResource("DbxSyntaxKeyword", view.ActualThemeVariant, out var keyword));
        Assert.True(view.TryFindResource("DbxSyntaxFunction", view.ActualThemeVariant, out var function));
        Assert.Equal(((ISolidColorBrush)keyword!).Color, ((ISolidColorBrush)BrushAt(0)!).Color);            // SELECT
        Assert.Equal(((ISolidColorBrush)function!).Color, ((ISolidColorBrush)BrushAt("SELECT o.id, ".Length)!).Color);   // count
        window.Close();
    }

    [AvaloniaFact]
    public void DefaultEditorFont_PrefersCascadiaMono_ThenConsolas()
    {
        var font = AppearanceApplier.EditorFont(Application.Current!, new EditorSettings());
        Assert.Equal(["Cascadia Mono", "Consolas"], font.FamilyNames.ToArray());
        Assert.Equal("Fira Code", AppearanceApplier.EditorFont(Application.Current!, new EditorSettings { FontFamily = "Fira Code" }).FamilyNames[0]);
    }
}
