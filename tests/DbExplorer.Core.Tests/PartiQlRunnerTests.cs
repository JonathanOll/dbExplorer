using DbExplorer.Core.Documents;
using DbExplorer.Core.Scripting;
using DbExplorer.Core.Scripting.PartiQl;

namespace DbExplorer.Core.Tests;

public class PartiQlRunnerTests
{
    private static ScriptStatement Stmt(string text) => new(text, 0, text.Length);
    private static readonly PartiQlOptions Open = new(false);

    [Fact]
    public async Task Allowed_SendsExactTextAndPageSize100()
    {
        var client = new FakeDocumentClient();
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM \"t\""), Open, null, default);
        Assert.Null(r.Error);
        Assert.False(r.Refused);
        var req = Assert.Single(client.PartiQlRequests);
        Assert.Equal("SELECT * FROM \"t\"", req.Statement);
        Assert.Equal(100, req.Limit);
        Assert.Equal(100, PartiQlRunner.PageSize);
        Assert.Null(req.NextToken);
    }

    [Theory]
    [InlineData(true, "Refused: this connection is read-only, only SELECT and EXISTS statements run.")]
    [InlineData(false, "Refused: editing statements are not available yet, only SELECT and EXISTS run.")]
    public async Task Write_RefusedWithoutClientCall_WordingFollowsReadOnly(bool readOnly, string expected)
    {
        var client = new FakeDocumentClient();
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("DELETE FROM \"t\" WHERE a = 1"), new PartiQlOptions(readOnly), null, default);
        Assert.True(r.Refused);
        Assert.Equal(expected, r.Error);
        Assert.Empty(client.PartiQlRequests);
        Assert.Empty(r.Items);
    }

    [Fact]
    public async Task Parameter_Refused()
    {
        var client = new FakeDocumentClient();
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM \"t\" WHERE pk = ?"), Open, null, default);
        Assert.True(r.Refused);
        Assert.Equal("Refused: parameters (?) are not supported yet.", r.Error);
        Assert.Empty(client.PartiQlRequests);
    }

    [Fact]
    public async Task QuestionMarkInString_IsNotAParameter()
    {
        var client = new FakeDocumentClient();
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM \"t\" WHERE a = '?'"), Open, null, default);
        Assert.False(r.Refused);
        Assert.Single(client.PartiQlRequests);
    }

    [Theory]
    [InlineData("SELECT 1; SELECT 2", "Refused: run one statement at a time.")]
    [InlineData("SELECT 'a", "Refused: unterminated string or quoted name.")]
    [InlineData("EXPLAIN SELECT 1", "Refused: this text is not a SELECT or EXISTS statement.")]
    [InlineData("-- nothing", "Refused: this text is not a SELECT or EXISTS statement.")]
    public async Task OtherRefusals_HaveExactText(string text, string expected)
    {
        var client = new FakeDocumentClient();
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt(text), Open, null, default);
        Assert.True(r.Refused);
        Assert.Equal(expected, r.Error);
        Assert.Empty(client.PartiQlRequests);
    }

    [Fact]
    public async Task PageWithItemsAndToken_IsReturned()
    {
        var client = new FakeDocumentClient();
        client.PartiQlPages.Enqueue(new PartiQlPage([new DocumentItem([])], "tok", 2.5));
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM t"), Open, null, default);
        Assert.Single(r.Items);
        Assert.Equal("tok", r.NextToken);
        Assert.Equal(2.5, r.ConsumedCapacity);
        Assert.True(r.Duration >= TimeSpan.Zero);
    }

    [Fact]
    public async Task EmptyPageWithToken_KeepsToken()
    {
        var client = new FakeDocumentClient();
        client.PartiQlPages.Enqueue(new PartiQlPage([], "more", null));
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM t"), Open, null, default);
        Assert.Empty(r.Items);
        Assert.Equal("more", r.NextToken);
        Assert.Null(r.Error);
    }

    [Fact]
    public async Task LastPage_HasNoToken()
    {
        var client = new FakeDocumentClient();
        client.PartiQlPages.Enqueue(new PartiQlPage([new DocumentItem([])], null, null));
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM t"), Open, "prev", default);
        Assert.Null(r.NextToken);
    }

    [Fact]
    public async Task NextToken_ForwardedUnchanged()
    {
        var client = new FakeDocumentClient();
        await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM t"), Open, " Tok/+= ", default);
        Assert.Equal(" Tok/+= ", Assert.Single(client.PartiQlRequests).NextToken);
    }

    [Fact]
    public async Task ClientException_BecomesError_NotRefused()
    {
        var client = new FakeDocumentClient { PartiQlFailure = new InvalidOperationException("PartiQL: Invalid NextToken") };
        var r = await PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM t"), Open, "stale", default);
        Assert.False(r.Refused);
        Assert.Equal("PartiQL: Invalid NextToken", r.Error);
        Assert.Empty(r.Items);
        Assert.Null(r.NextToken);
    }

    [Fact]
    public async Task Cancellation_Propagates()
    {
        var client = new FakeDocumentClient();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PartiQlRunner.ExecuteAsync(client, Stmt("SELECT * FROM t"), Open, null, cts.Token));
    }
}
