using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentQueryPlannerTests
{
    private static readonly KeyAttribute[] TableKeys =
    [
        new("pk", "S", KeyRole.Partition),
        new("sk", "N", KeyRole.Sort),
    ];

    private static readonly TableDescription Table = new(
        "Orders",
        TableKeys,
        [
            new IndexDescription(
                "gsi1", IndexKind.Global,
                [new KeyAttribute("gk", "S", KeyRole.Partition), new KeyAttribute("gs", "N", KeyRole.Sort)],
                "ALL", null, null),
        ],
        "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");

    private static readonly TableDescription BinaryKeyTable = new(
        "Blobs",
        [new KeyAttribute("id", "S", KeyRole.Partition), new KeyAttribute("blob", "B", KeyRole.Sort)],
        [], "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");

    private static readonly TableDescription NoSortTable = new(
        "Flat",
        [new KeyAttribute("id", "N", KeyRole.Partition)],
        [], "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");

    private static DocumentQuerySpec Spec(
        string? index = null, string partition = "", DocumentSortSpec? sort = null, params DocumentFilterSpec[] filters) =>
        new(index, partition, sort, filters);

    private static DocumentFilterSpec Filter(string name, FilterOp op, string? value, string type = "S") =>
        new(name, op, value, type);

    private static void AssertSingleError(DocumentReadPlan plan, string field, string message)
    {
        Assert.Null(plan.FirstRequest);
        var error = Assert.Single(plan.Errors);
        Assert.Equal(field, error.Field);
        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void Plan_NoPartition_IsAScan()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec());

        Assert.Empty(plan.Errors);
        Assert.Equal(DocumentMode.Scan, plan.Mode);
        Assert.Equal("Scan", plan.ModeText);
        Assert.NotNull(plan.FirstRequest);
        Assert.Null(plan.FirstRequest.Key);
        Assert.Equal("Orders", plan.FirstRequest.Table);
        Assert.Null(plan.FirstRequest.Index);
        Assert.Null(plan.FirstRequest.Cursor);
        Assert.Equal(TableKeys, plan.KeySchema);
    }

    [Fact]
    public void Plan_Partition_IsAQuery()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(partition: "u1"));

        Assert.Empty(plan.Errors);
        Assert.Equal(DocumentMode.Query, plan.Mode);
        Assert.Equal("Query on pk", plan.ModeText);
        Assert.NotNull(plan.FirstRequest?.Key);
        Assert.Equal("pk", plan.FirstRequest.Key.PartitionName);
        Assert.Equal(new DocString("u1"), plan.FirstRequest.Key.PartitionValue);
        Assert.Null(plan.FirstRequest.Key.Sort);
    }

    [Fact]
    public void Plan_StringPartition_IsNotTrimmed()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(partition: " u1 "));

        Assert.Equal(new DocString(" u1 "), plan.FirstRequest!.Key!.PartitionValue);
    }

    [Fact]
    public void Plan_Index_Query()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(index: "gsi1", partition: "g1"));

        Assert.Empty(plan.Errors);
        Assert.Equal(DocumentMode.Query, plan.Mode);
        Assert.Equal("Query on index gsi1", plan.ModeText);
        Assert.Equal("gsi1", plan.FirstRequest!.Index);
        Assert.Equal("gk", plan.FirstRequest.Key!.PartitionName);
        Assert.Equal(["gk", "gs"], plan.KeySchema.Select(k => k.Name));
    }

    [Fact]
    public void Plan_Index_Scan()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(index: "gsi1"));

        Assert.Empty(plan.Errors);
        Assert.Equal(DocumentMode.Scan, plan.Mode);
        Assert.Equal("Scan on index gsi1", plan.ModeText);
        Assert.Equal("gsi1", plan.FirstRequest!.Index);
        Assert.Null(plan.FirstRequest.Key);
        Assert.Equal(["gk", "gs"], plan.KeySchema.Select(k => k.Name));
    }

    [Theory]
    [InlineData(SortOp.Eq)]
    [InlineData(SortOp.Lt)]
    [InlineData(SortOp.Le)]
    [InlineData(SortOp.Gt)]
    [InlineData(SortOp.Ge)]
    public void Plan_SortOps(SortOp op)
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(partition: "u1", sort: new DocumentSortSpec(op, "42", null)));

        Assert.Empty(plan.Errors);
        var sort = plan.FirstRequest!.Key!.Sort;
        Assert.NotNull(sort);
        Assert.Equal("sk", sort.Name);
        Assert.Equal(op, sort.Op);
        Assert.Equal(new DocNumber("42"), sort.Value);
        Assert.Null(sort.Value2);
    }

    [Fact]
    public void Plan_SortOps_Between_CarriesBothValuesTyped()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Between, "1", "9")));

        Assert.Empty(plan.Errors);
        var sort = plan.FirstRequest!.Key!.Sort!;
        Assert.Equal(SortOp.Between, sort.Op);
        Assert.Equal(new DocNumber("1"), sort.Value);
        Assert.Equal(new DocNumber("9"), sort.Value2);
    }

    [Fact]
    public void Plan_SortOps_BeginsWith_OnAStringSortKey()
    {
        var table = Table with { Keys = [TableKeys[0], new KeyAttribute("sk", "S", KeyRole.Sort)] };

        var plan = DocumentQueryPlanner.Plan(
            table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.BeginsWith, "2026-", null)));

        Assert.Empty(plan.Errors);
        var sort = plan.FirstRequest!.Key!.Sort!;
        Assert.Equal(SortOp.BeginsWith, sort.Op);
        Assert.Equal(new DocString("2026-"), sort.Value);
    }

    [Fact]
    public void Plan_BinaryKeys_AreDecodedFromBase64()
    {
        var plan = DocumentQueryPlanner.Plan(
            BinaryKeyTable, Spec(partition: "a", sort: new DocumentSortSpec(SortOp.BeginsWith, "AQID", null)));

        Assert.Empty(plan.Errors);
        var value = Assert.IsType<DocBinary>(plan.FirstRequest!.Key!.Sort!.Value);
        Assert.Equal(new byte[] { 1, 2, 3 }, value.Bytes);
    }

    [Fact]
    public void Plan_Limit_Is100ByDefault()
    {
        Assert.Equal(100, DocumentQueryPlanner.Plan(Table, Spec()).FirstRequest!.Limit);
        Assert.Equal(25, DocumentQueryPlanner.Plan(Table, Spec(), limit: 25).FirstRequest!.Limit);
    }

    [Fact]
    public void Plan_Rejects_ANumberKeyGivenText()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Eq, "abc", null)));

        AssertSingleError(plan, "Sort", "\"abc\" is not a number (sk is a number key).");
    }

    [Fact]
    public void Plan_Rejects_ANumberPartitionGivenText()
    {
        var plan = DocumentQueryPlanner.Plan(NoSortTable, Spec(partition: "abc"));

        AssertSingleError(plan, "Partition", "\"abc\" is not a number (id is a number key).");
    }

    [Fact]
    public void Plan_Rejects_BetweenSecondValueThatIsNotANumber()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Between, "1", "x")));

        AssertSingleError(plan, "Sort2", "\"x\" is not a number (sk is a number key).");
    }

    [Fact]
    public void Plan_Rejects_BinaryKeyThatIsNotBase64()
    {
        var plan = DocumentQueryPlanner.Plan(
            BinaryKeyTable, Spec(partition: "a", sort: new DocumentSortSpec(SortOp.Eq, "not base64!", null)));

        AssertSingleError(plan, "Sort", "\"not base64!\" is not valid base64 (blob is a binary key).");
    }

    [Fact]
    public void Plan_Rejects_AnUnknownIndex()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(index: "nope", partition: "u1"));

        AssertSingleError(plan, "Index", "The index \"nope\" was not found on this table.");
    }

    [Fact]
    public void Plan_Rejects_AnIndexNameWithAnotherCase()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(index: "GSI1"));

        AssertSingleError(plan, "Index", "The index \"GSI1\" was not found on this table.");
    }

    [Fact]
    public void Plan_Rejects_ASortWithNoPartition()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(sort: new DocumentSortSpec(SortOp.Eq, "1", null)));

        AssertSingleError(plan, "Sort", "A sort condition needs a partition key value.");
    }

    [Fact]
    public void Plan_Rejects_ASortOnAKeyWithoutSortKey()
    {
        var plan = DocumentQueryPlanner.Plan(
            NoSortTable, Spec(partition: "1", sort: new DocumentSortSpec(SortOp.Eq, "1", null)));

        AssertSingleError(plan, "Sort", "This key has no sort key.");
    }

    [Fact]
    public void Plan_Rejects_BetweenWithoutItsSecondValue()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Between, "1", null)));

        AssertSingleError(plan, "Sort2", "Between needs two values.");
    }

    // A blank lower bound would be sent as an empty key value, which the server refuses with a ValidationException.
    [Fact]
    public void Plan_Rejects_BetweenWithoutItsFirstValue()
    {
        var table = Table with { Keys = [TableKeys[0], new KeyAttribute("sk", "S", KeyRole.Sort)] };

        var plan = DocumentQueryPlanner.Plan(
            table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Between, "", "b")));

        AssertSingleError(plan, "Sort", "Enter a value.");
    }

    // A chosen operator is a request for a condition: a blank value is an error, not a silent "no condition".
    [Theory]
    [InlineData(SortOp.Eq)]
    [InlineData(SortOp.Lt)]
    [InlineData(SortOp.BeginsWith)]
    public void Plan_Rejects_ASortOperatorWithoutValue(SortOp op)
    {
        var table = Table with { Keys = [TableKeys[0], new KeyAttribute("sk", "S", KeyRole.Sort)] };

        var plan = DocumentQueryPlanner.Plan(table, Spec(partition: "u1", sort: new DocumentSortSpec(op, " ", null)));

        AssertSingleError(plan, "Sort", "Enter a value.");
    }

    [Theory]
    [InlineData(FilterOp.Lt)]
    [InlineData(FilterOp.Le)]
    [InlineData(FilterOp.Gt)]
    [InlineData(FilterOp.Ge)]
    public void Plan_Rejects_AnOrderingComparisonOnABool(FilterOp op)
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("done", op, "true", "BOOL")));

        AssertSingleError(plan, "Filter0", "true / false only compare with = or <>.");
    }

    [Fact]
    public void Plan_Rejects_BeginsWithOnANumberSortKey()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.BeginsWith, "1", null)));

        AssertSingleError(plan, "Sort", "begins_with works on text and binary keys.");
    }

    [Fact]
    public void Plan_Rejects_AFilterOnTheSortKey_InAQuery()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", filters: Filter("sk", FilterOp.Eq, "1", "N")));

        AssertSingleError(plan, "Filter0", "Key attributes cannot be filtered in a Query: use the key condition.");
    }

    [Fact]
    public void Plan_Rejects_AFilterOnThePartitionKey_InAQuery()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", filters: [Filter("a", FilterOp.Exists, null), Filter("pk", FilterOp.Eq, "x")]));

        AssertSingleError(plan, "Filter1", "Key attributes cannot be filtered in a Query: use the key condition.");
    }

    [Fact]
    public void Plan_Rejects_AFilterWithABlankName()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("  ", FilterOp.Eq, "x")));

        AssertSingleError(plan, "Filter0", "Name the attribute.");
    }

    [Fact]
    public void Plan_Rejects_AFilterWithoutValue()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("status", FilterOp.Eq, "")));

        AssertSingleError(plan, "Filter0", "Enter a value.");
    }

    [Fact]
    public void Plan_Rejects_ANumberFilterGivenText()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("age", FilterOp.Gt, "x", "N")));

        AssertSingleError(plan, "Filter0", "\"x\" is not a number (age is a number).");
    }

    [Fact]
    public void Plan_Rejects_ABoolFilterGivenText()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("done", FilterOp.Eq, "yes", "BOOL")));

        AssertSingleError(plan, "Filter0", "\"yes\" is not true or false.");
    }

    [Theory]
    [InlineData(FilterOp.Contains)]
    [InlineData(FilterOp.BeginsWith)]
    public void Plan_Rejects_TextOperatorsOnANumber(FilterOp op)
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("age", op, "1", "N")));

        AssertSingleError(plan, "Filter0", "contains and begins_with work on text.");
    }

    [Fact]
    public void Plan_Rejects_AnUnknownFilterType()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("age", FilterOp.Eq, "1", "X")));

        AssertSingleError(plan, "Filter0", "The type must be S, N or BOOL.");
    }

    [Fact]
    public void Plan_ReportsEveryErrorAtOnce()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table,
            Spec(
                partition: "u1",
                sort: new DocumentSortSpec(SortOp.Eq, "abc", null),
                filters: [Filter("", FilterOp.Exists, null), Filter("a", FilterOp.Eq, "")]));

        Assert.Null(plan.FirstRequest);
        Assert.Equal(["Sort", "Filter0", "Filter1"], plan.Errors.Select(e => e.Field));
    }

    [Fact]
    public void Plan_FilterOnAKeyAttribute_InAScan_IsAllowed()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("pk", FilterOp.BeginsWith, "u")));

        Assert.Empty(plan.Errors);
        var filter = Assert.Single(plan.FirstRequest!.Filters);
        Assert.Equal("pk", filter.Name);
    }

    [Fact]
    public void Plan_Types_Filters()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table,
            Spec(filters:
            [
                Filter("s", FilterOp.Eq, "text", "S"),
                Filter("n", FilterOp.Ge, "12", "N"),
                Filter("b", FilterOp.Ne, "TRUE", "BOOL"),
                Filter("c", FilterOp.Eq, "false", "BOOL"),
                Filter("e", FilterOp.Exists, null),
                Filter("x", FilterOp.NotExists, "ignored", "N"),
            ]));

        Assert.Empty(plan.Errors);
        var filters = plan.FirstRequest!.Filters;
        Assert.Equal(6, filters.Count);
        Assert.Equal(new DocString("text"), filters[0].Value);
        Assert.Equal(new DocNumber("12"), filters[1].Value);
        Assert.Equal(new DocBool(true), filters[2].Value);
        Assert.Equal(new DocBool(false), filters[3].Value);
        Assert.Equal(FilterOp.Exists, filters[4].Op);
        Assert.Null(filters[4].Value);
        Assert.Equal(FilterOp.NotExists, filters[5].Op);
        Assert.Null(filters[5].Value);
    }

    [Fact]
    public void Plan_FilterNames_AreKeptAsTyped()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("a.b c-d", FilterOp.Eq, "x")));

        Assert.Equal("a.b c-d", plan.FirstRequest!.Filters[0].Name);
    }

    [Fact]
    public void Plan_NamesAreCaseSensitive()
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", filters: Filter("Pk", FilterOp.Eq, "x")));

        Assert.Empty(plan.Errors);
        Assert.Equal("Pk", Assert.Single(plan.FirstRequest!.Filters).Name);
    }

    [Theory]
    [InlineData("007")]
    [InlineData("1E+125")]
    [InlineData("-0.50")]
    [InlineData("12345678901234567890123456789012345678")]
    public void Plan_NumberText_IsKeptAsTyped(string text)
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Eq, text, null)));

        Assert.Equal(new DocNumber(text), plan.FirstRequest!.Key!.Sort!.Value);

        var scan = DocumentQueryPlanner.Plan(Table, Spec(filters: Filter("n", FilterOp.Eq, text, "N")));
        Assert.Equal(new DocNumber(text), scan.FirstRequest!.Filters[0].Value);
    }

    [Theory]
    [InlineData("1.")]
    [InlineData(".5")]
    [InlineData("1e")]
    [InlineData("+1")]
    [InlineData("1 ")]
    [InlineData("12\n")]
    [InlineData("١٢")]
    [InlineData("1_000")]
    public void Plan_MalformedNumberText_NeverBecomesADocNumber(string text)
    {
        var plan = DocumentQueryPlanner.Plan(
            Table, Spec(partition: "u1", sort: new DocumentSortSpec(SortOp.Eq, text, null)));

        Assert.Null(plan.FirstRequest);
        Assert.NotEmpty(plan.Errors);
    }

    [Fact]
    public void WithCursor_ReplacesOnlyTheCursor()
    {
        var plan = DocumentQueryPlanner.Plan(Table, Spec(partition: "u1"));
        var cursor = new DocumentCursor([new KeyValuePair<string, DocumentValue>("pk", new DocString("u9"))]);

        var next = DocumentQueryPlanner.WithCursor(plan.FirstRequest!, cursor);
        var first = DocumentQueryPlanner.WithCursor(next, null);

        Assert.Same(cursor, next.Cursor);
        Assert.Equal(plan.FirstRequest!.Key, next.Key);
        Assert.Equal(plan.FirstRequest.Limit, next.Limit);
        Assert.Null(first.Cursor);
    }
}
