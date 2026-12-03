using DbExplorer.Core.Metadata;
using DbExplorer.Core.Model;

namespace DbExplorer.Core.Tests;

public class MetadataTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dbx-meta-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static TableInfo Table(string? schema, string name, bool isView, params string[] columns) =>
        new(new TableRef(schema, name),
            isView,
            columns.Select((c, i) => new ColumnInfo(c, "text", typeof(string), true, i == 0, i)).ToList(),
            [],
            []);

    // ---- MetadataCache ----

    private static ConnectionConfig Cfg(
        Guid? id = null, string host = "db1", string database = "shop", string user = "app", string? password = "secret",
        DbKind kind = DbKind.Postgres) =>
        new(id ?? Guid.NewGuid(), "Shop", kind, null, host, 5432, database, user, password, false, false, false);

    [Fact]
    public void Cache_SaveLoad_RoundTrips()
    {
        var cache = new MetadataCache(Path.Combine(_dir, "nested", "cache"));
        var cfg = Cfg();

        cache.Save(cfg, [
            Table("dbo", "Users", false, "Id", "Email"),
            Table(null, "ActiveUsers", true, "Id")
        ]);

        var loaded = cache.Load(cfg);

        Assert.Equal(2, loaded.Count);
        Assert.Equal(new TableRef("dbo", "Users"), loaded[0].Ref);
        Assert.False(loaded[0].IsView);
        Assert.Equal(["Id", "Email"], loaded[0].Columns);
        Assert.Equal(new TableRef(null, "ActiveUsers"), loaded[1].Ref);
        Assert.True(loaded[1].IsView);
        Assert.Equal(["Id"], loaded[1].Columns);
    }

    [Fact]
    public void Cache_Load_ReturnsEmptyWhenNoFile()
    {
        var cache = new MetadataCache(_dir);

        Assert.Empty(cache.Load(Cfg()));
    }

    [Fact]
    public void Cache_CorruptFile_ReturnsEmpty()
    {
        var cache = new MetadataCache(_dir);
        var cfg = Cfg();
        cache.Save(cfg, [Table(null, "T", false, "A")]);
        var file = Directory.GetFiles(_dir, "*.json").Single();
        File.WriteAllText(file, "{ not valid json ]");

        Assert.Empty(cache.Load(cfg));
    }

    [Fact]
    public void Cache_Save_OverwritesPreviousSchema()
    {
        var cache = new MetadataCache(_dir);
        var cfg = Cfg();
        cache.Save(cfg, [Table(null, "Old", false, "A")]);

        cache.Save(cfg, [Table(null, "New", false, "B")]);

        Assert.Equal("New", Assert.Single(cache.Load(cfg)).Ref.Name);
    }

    [Fact]
    public void Cache_Delete_RemovesOnlyThatConnection()
    {
        var cache = new MetadataCache(_dir);
        var a = Cfg();
        var b = Cfg();
        cache.Save(a, [Table(null, "A", false, "X")]);
        cache.Save(b, [Table(null, "B", false, "X")]);

        cache.Delete(a.Id);
        cache.Delete(Guid.NewGuid()); // unknown id is a no-op

        Assert.Empty(cache.Load(a));
        Assert.Single(cache.Load(b));
    }

    [Fact]
    public void Cache_Load_IgnoresTheFile_WhenTheConnectionWasRepointed()
    {
        var cache = new MetadataCache(_dir);
        var id = Guid.NewGuid();
        cache.Save(Cfg(id, host: "db1"), [Table(null, "Users", false, "Id")]);

        Assert.Single(cache.Load(Cfg(id, host: "db1")));
        Assert.Empty(cache.Load(Cfg(id, host: "db2")));
        Assert.Empty(cache.Load(Cfg(id, database: "other")));
        Assert.Empty(cache.Load(Cfg(id, user: "someone")));
        Assert.Empty(cache.Load(Cfg(id, kind: DbKind.SqlServer)));
        Assert.Empty(cache.Load(Cfg(id) with { Port = 6543 }));
        Assert.Empty(cache.Load(Cfg(id) with { Auth = AuthMode.Integrated }));
        Assert.Empty(cache.Load(Cfg(id) with { Ssh = new SshTunnelConfig("jump", 22, "u", SshAuthKind.Password) }));
    }

    [Fact]
    public void Cache_Load_StillMatches_WhenOnlyCosmeticOrSecretFieldsChange()
    {
        var cache = new MetadataCache(_dir);
        var id = Guid.NewGuid();
        var saved = Cfg(id, password: "old");
        cache.Save(saved, [Table(null, "Users", false, "Id")]);

        var edited = Cfg(id, password: "new") with
        {
            Name = "Renamed", Folder = "Work", ReadOnly = true, Environment = DbEnvironment.Production,
        };

        Assert.Single(cache.Load(edited));
    }

    [Fact]
    public void Fingerprint_HoldsNoSecret()
    {
        var plain = ConnectionFingerprint.Of(Cfg(password: "hunter2"));
        var withSecrets = ConnectionFingerprint.Of(Cfg(password: "other") with
        {
            Ssh = null,
            Tls = new TlsConfig(ProtectedKeyPassphrase: "p"),
        });

        Assert.Equal(plain, withSecrets);
        Assert.DoesNotContain("hunter2", plain);
        Assert.NotEqual(plain, ConnectionFingerprint.Of(Cfg(host: "elsewhere")));
    }

    [Fact]
    public void Fingerprint_OfRelationalConnection_IsUnchanged()
    {
        // Pinned from the code before the DynamoDB settings were hashed: a change here would orphan every cache file written so far.
        var id = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var postgres = ConnectionFingerprint.Of(Cfg(id));
        var viaSsh = ConnectionFingerprint.Of(
            Cfg(id, kind: DbKind.SqlServer) with { Auth = AuthMode.Integrated, Ssh = new SshTunnelConfig("jump", 22, "u", SshAuthKind.Password) });
        var sqlite = ConnectionFingerprint.Of(
            new ConnectionConfig(id, "Local", DbKind.Sqlite, null, null, null, "C:\\data\\shop.db", null, null, false, false, false));
        Assert.Equal("6BF634820BF06853FD8A097977CCBD4A80B799AD751A03735FB5877F95FBC147", postgres);
        Assert.Equal("DF386D162A021F4CB4075E07FDF39D5C17A2C8F937B50B741A4ADDAE0CA8FB21", viaSsh);
        Assert.Equal("72F04B56D87C6F02F19ABCE2E5B8E2F5601EF27F6ADDE5152431933870DF2683", sqlite);
    }

    private static ConnectionConfig Doc(AwsConfig aws, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), "Orders", DbKind.DynamoDb, null, null, null, aws.Region, null, null, false, false, false) { Aws = aws };

    [Fact]
    public void Fingerprint_ChangesWithAwsEndpointRegionAndProfile()
    {
        var baseline = new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev");
        var fingerprint = ConnectionFingerprint.Of(Doc(baseline));

        Assert.Equal(fingerprint, ConnectionFingerprint.Of(Doc(baseline)));   // stable
        Assert.NotEqual(fingerprint, ConnectionFingerprint.Of(Doc(baseline with { Region = "us-east-1" })));
        Assert.NotEqual(fingerprint, ConnectionFingerprint.Of(Doc(baseline with { Endpoint = "http://localhost:4566" })));
        Assert.NotEqual(fingerprint, ConnectionFingerprint.Of(Doc(baseline with { Profile = "prod" })));
        Assert.NotEqual(fingerprint, ConnectionFingerprint.Of(Doc(baseline with { Auth = AwsAuthKind.AccessKeys })));
        Assert.NotEqual(fingerprint, ConnectionFingerprint.Of(Doc(baseline with { RoleArn = "arn:aws:iam::1:role/r" })));
        Assert.NotEqual(ConnectionFingerprint.Of(Doc(baseline) with { Aws = null }), fingerprint);   // a document config without settings
    }

    [Fact]
    public void SaveTableNames_RoundTrips()
    {
        var cache = new MetadataCache(_dir);
        var cfg = Doc(new AwsConfig("eu-west-3", AwsAuthKind.Profile, "dev"));

        cache.SaveTableNames(cfg, ["orders", "customers"]);

        var loaded = cache.Load(cfg);
        Assert.Equal(["orders", "customers"], loaded.Select(t => t.Ref.Name));
        Assert.All(loaded, t =>
        {
            Assert.Null(t.Ref.Schema);
            Assert.False(t.IsView);
            Assert.Empty(t.Columns);
        });
        Assert.Empty(cache.Load(Doc(new AwsConfig("us-east-1", AwsAuthKind.Profile, "dev"), cfg.Id)));   // another region: not offered
    }

    [Fact]
    public void Cache_Load_ReturnsEmpty_ForAnOldFileWithoutFingerprint()
    {
        var cache = new MetadataCache(_dir);
        var cfg = Cfg();
        Directory.CreateDirectory(_dir);
        // The format before the fingerprint: a bare array of tables.
        File.WriteAllText(Path.Combine(_dir, cfg.Id.ToString("N") + ".json"),
            """[{"Ref":{"Schema":null,"Name":"Users"},"IsView":false,"Columns":["Id"]}]""");

        Assert.Empty(cache.Load(cfg));

        cache.Save(cfg, [Table(null, "Users", false, "Id")]);   // the next connect rewrites it
        Assert.Single(cache.Load(cfg));
    }

    [Fact]
    public void Cache_Load_ReturnsEmpty_ForAnUnknownVersion()
    {
        var cache = new MetadataCache(_dir);
        var cfg = Cfg();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, cfg.Id.ToString("N") + ".json"),
            $$"""{"version":999,"fingerprint":"{{ConnectionFingerprint.Of(cfg)}}","tables":[{"Ref":{"Schema":null,"Name":"Users"},"IsView":false,"Columns":["Id"]}]}""");

        Assert.Empty(cache.Load(cfg));
    }

    [Fact]
    public void CachedSchema_BuildsPlaceholderTablesFromNames()
    {
        var schema = CachedSchema.From([
            new CachedTable(new TableRef("dbo", "Users"), false, ["Id", "Email"]),
            new CachedTable(new TableRef("dbo", "Active"), true, ["Id"]),
        ]);

        Assert.True(schema.IsFromCache);
        var users = schema.Tables[0];
        Assert.Equal(new TableRef("dbo", "Users"), users.Ref);
        Assert.False(users.IsView);
        Assert.True(schema.Tables[1].IsView);
        Assert.Equal(["Id", "Email"], users.Columns.Select(c => c.Name));
        Assert.Equal([0, 1], users.Columns.Select(c => c.Ordinal));
        Assert.All(users.Columns, c =>
        {
            Assert.Equal("", c.DataType);
            Assert.Equal(typeof(object), c.ClrType);
            Assert.False(c.Nullable);
            Assert.False(c.IsPrimaryKey);
            Assert.Null(c.Comment);
        });
        Assert.Empty(users.ForeignKeys);
        Assert.Empty(users.Indexes);
        Assert.Null(users.Comment);
        Assert.Empty(((DbExplorer.Core.Scripting.ICompletionSchema)schema).Routines);
        Assert.False(((DbExplorer.Core.Scripting.ICompletionSchema)new DbExplorer.Core.Scripting.TableListSchema([])).IsFromCache);
    }

    // ---- FuzzyMatcher ----

    [Fact]
    public void Score_NoMatch_ReturnsNull()
    {
        Assert.Null(FuzzyMatcher.Score("xyz", "users"));
        Assert.Null(FuzzyMatcher.Score("sru", "users")); // order matters
        Assert.Null(FuzzyMatcher.Score("userss", "users")); // query longer than candidate
    }

    [Fact]
    public void Score_PrefixBeatsScattered()
    {
        var prefix = FuzzyMatcher.Score("usr", "users");
        var scattered = FuzzyMatcher.Score("usr", "unusual_records");

        Assert.NotNull(prefix);
        Assert.NotNull(scattered);
        Assert.True(prefix > scattered);
    }

    [Fact]
    public void Score_CamelCaseInitials()
    {
        var camel = FuzzyMatcher.Score("pd", "ProductDetail");
        var inner = FuzzyMatcher.Score("pd", "Upload");

        Assert.NotNull(camel);
        Assert.NotNull(inner);
        Assert.True(camel > inner);
    }

    [Fact]
    public void Score_WordBoundaryBeatsMidWord()
    {
        var boundary = FuzzyMatcher.Score("od", "order_detail");
        var mid = FuzzyMatcher.Score("od", "product");

        Assert.True(boundary > mid);
    }

    [Fact]
    public void Score_ShorterCandidateWins()
    {
        Assert.True(FuzzyMatcher.Score("user", "users") > FuzzyMatcher.Score("user", "users_archive_2020"));
    }

    [Fact]
    public void Score_IsCaseInsensitive()
    {
        Assert.NotNull(FuzzyMatcher.Score("USERS", "users"));
        Assert.Equal(FuzzyMatcher.Score("users", "Users"), FuzzyMatcher.Score("USERS", "users"));
    }

    [Fact]
    public void Score_EmptyQuery_MatchesEverything()
    {
        Assert.NotNull(FuzzyMatcher.Score("", "anything"));
    }

    [Fact]
    public void Rank_OrdersByScoreThenName_AndTakes()
    {
        string[] names = ["users_b", "users_a", "unusual_records", "orders", "users"];

        var ranked = FuzzyMatcher.Rank("usr", names, n => n, take: 3);

        // "users" is shortest prefix match; ties between users_a / users_b broken by name.
        Assert.Equal(["users", "users_a", "users_b"], ranked);
    }

    [Fact]
    public void Rank_ExcludesNonMatches()
    {
        var ranked = FuzzyMatcher.Rank("zzz", new[] { "users", "orders" }, n => n, take: 10);

        Assert.Empty(ranked);
    }

    [Fact]
    public void Rank_EmptyQuery_ReturnsFirstNAlphabetical()
    {
        string[] names = ["beta", "Alpha", "delta", "charlie"];

        var ranked = FuzzyMatcher.Rank("", names, n => n, take: 3);

        Assert.Equal(["Alpha", "beta", "charlie"], ranked);
    }

    [Fact]
    public void Rank_NonPositiveTake_ReturnsEmpty()
    {
        Assert.Empty(FuzzyMatcher.Rank("u", new[] { "users" }, n => n, take: 0));
    }

    [Theory]
    [InlineData("usr", "users")]
    [InlineData("ord", "public.order_items")]
    [InlineData("pd", "ProductDetail")]
    [InlineData("sch2", "schema2.table")]
    [InlineData("xyz", "users")]
    [InlineData("sru", "users")]
    [InlineData("userss", "users")]
    public void ScoreFast_MatchesWhatScoreMatches_NeverAboveIt(string query, string candidate)
    {
        var best = FuzzyMatcher.Score(query, candidate);
        var fast = FuzzyMatcher.ScoreFast(query, candidate);

        Assert.Equal(best is null, fast is null);
        if (best is not null) Assert.True(fast <= best);
    }

    [Fact]
    public void ScoreFast_WordAsWritten_ScoresLikeScore()
    {
        Assert.Equal(FuzzyMatcher.Score("users", "users"), FuzzyMatcher.ScoreFast("USERS", "users"));
        Assert.Equal(FuzzyMatcher.Score("ord", "orders"), FuzzyMatcher.ScoreFast("ord", "orders"));
    }
}
