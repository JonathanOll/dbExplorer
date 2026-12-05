using DbExplorer.Core.Documents;
using Xunit;

namespace DbExplorer.Core.Tests;

public class DocumentEditPlannerTests
{
    private static TableDescription Table(bool sort = true, string pkType = "S", string skType = "N")
    {
        var keys = new List<KeyAttribute> { new("pk", pkType, KeyRole.Partition) };
        if (sort) keys.Add(new("sk", skType, KeyRole.Sort));
        return new TableDescription("orders", keys, [], "PAY_PER_REQUEST", null, null, null, null, null, null, "ACTIVE");
    }

    private static DocumentItem Item(params (string, DocumentValue)[] a) =>
        new(a.Select(x => new KeyValuePair<string, DocumentValue>(x.Item1, x.Item2)).ToList());

    private static DocumentItem Base(params (string, DocumentValue)[] extra) =>
        Item([("pk", new DocString("a")), ("sk", new DocNumber("3")), .. extra]);

    [Fact]
    public void NoChange_WhenEqual_AndMapOrderOrSetOrderOnly()
    {
        var o = Base(("m", new DocMap([new("x", new DocString("1")), new("y", new DocString("2"))])),
                     ("s", new DocStringSet(["a", "b"])));
        var e = Base(("s", new DocStringSet(["b", "a"])),
                     ("m", new DocMap([new("y", new DocString("2")), new("x", new DocString("1"))])));
        var plan = DocumentEditPlanner.PlanEdit(Table(), o, e);
        Assert.Equal(EditPlanKind.NoChange, plan.Kind);
        Assert.Null(plan.Update);
    }

    [Fact]
    public void Mixed_SetAddRemove_ChecksOnlyTouched()
    {
        var o = Base(("a", new DocString("1")), ("b", new DocString("2")), ("c", new DocString("3")), ("keep", new DocBool(true)));
        var e = Base(("a", new DocString("1x")), ("keep", new DocBool(true)), ("b", new DocString("2")), ("d", new DocNumber("4")));
        var plan = DocumentEditPlanner.PlanEdit(Table(), o, e);
        Assert.Equal(EditPlanKind.Update, plan.Kind);
        Assert.Equal(["a", "d"], plan.Set);
        Assert.Equal(["c"], plan.Removed);
        var u = plan.Update!;
        Assert.Equal(["a", "d", "c"], u.Changes.Select(c => c.Name));
        Assert.Null(u.Changes[2].NewValue);
        Assert.Equal(["a", "d", "c"], u.Expected.Select(c => c.Name));
        Assert.Equal(new DocString("1"), u.Expected[0].Expected);
        Assert.Null(u.Expected[1].Expected);
        Assert.Equal(new DocString("3"), u.Expected[2].Expected);
        Assert.Equal(["pk", "sk"], u.Key.Attributes.Select(k => k.Key));
    }

    [Fact]
    public void NestedChange_ReplacesWholeTopLevelAttribute()
    {
        var o = Base(("m", new DocMap([new("x", new DocString("1")), new("y", new DocString("2"))])));
        var e = Base(("m", new DocMap([new("x", new DocString("1")), new("y", new DocString("3"))])));
        var plan = DocumentEditPlanner.PlanEdit(Table(), o, e);
        Assert.Single(plan.Update!.Changes);
        Assert.Equal("m", plan.Update.Changes[0].Name);
        Assert.Equal(e.Attributes[2].Value, plan.Update.Changes[0].NewValue);
    }

    [Fact]
    public void NameWithDot_IsPlainName()
    {
        var plan = DocumentEditPlanner.PlanEdit(Table(), Base(("a.b", new DocString("1"))), Base(("a.b", new DocString("2"))));
        Assert.Equal("a.b", plan.Update!.Changes[0].Name);
    }

    [Fact]
    public void KeyChange_ValueTypeRemoval_IsInvalid()
    {
        var o = Base();
        foreach (var e in new[]
        {
            Item(("pk", new DocString("z")), ("sk", new DocNumber("3"))),
            Item(("pk", new DocNumber("1")), ("sk", new DocNumber("3"))),
            Item(("pk", new DocString("a"))),
        })
        {
            var plan = DocumentEditPlanner.PlanEdit(Table(), o, e);
            Assert.Equal(EditPlanKind.Invalid, plan.Kind);
            Assert.Equal(DocumentEditPlanner.KeyChangeMessage, plan.Errors[0].Message);
        }
    }

    [Fact]
    public void Edit_WithoutSortKey()
    {
        var o = Item(("pk", new DocString("a")), ("x", new DocString("1")));
        var e = Item(("pk", new DocString("a")), ("x", new DocString("2")));
        var plan = DocumentEditPlanner.PlanEdit(Table(sort: false), o, e);
        Assert.Single(plan.Update!.Key.Attributes);
    }

    [Fact]
    public void Edit_DoesNotMutateInputs()
    {
        var o = Base(("a", new DocString("1")));
        var e = Base(("a", new DocString("2")));
        DocumentEditPlanner.PlanEdit(Table(), o, e);
        Assert.Equal(3, o.Attributes.Count);
        Assert.Equal(new DocString("1"), o.Attributes[2].Value);
        Assert.Equal(new DocString("2"), e.Attributes[2].Value);
    }

    [Fact]
    public void Create_PutsWithPartitionNotExists_AndKeepsExtras()
    {
        var plan = DocumentEditPlanner.PlanCreate(Table(), Base(("x", new DocString("1"))));
        Assert.Equal(EditPlanKind.Create, plan.Kind);
        Assert.Equal("pk", plan.Put!.MustNotExistKey);
        Assert.Equal(3, plan.Put.Item.Attributes.Count);
    }

    [Fact]
    public void Create_WithoutSortKey()
    {
        var plan = DocumentEditPlanner.PlanCreate(Table(sort: false), Item(("pk", new DocString("a"))));
        Assert.Equal(EditPlanKind.Create, plan.Kind);
    }

    [Fact]
    public void Create_RejectsMissingWrongTypeAndEmptyKeys()
    {
        var t = Table();
        Assert.Equal(EditPlanKind.Invalid, DocumentEditPlanner.PlanCreate(t, Item(("pk", new DocString("a")))).Kind);
        Assert.Equal(EditPlanKind.Invalid,
            DocumentEditPlanner.PlanCreate(t, Item(("pk", new DocString("a")), ("sk", new DocString("3")))).Kind);
        var empty = DocumentEditPlanner.PlanCreate(t, Item(("pk", new DocString("")), ("sk", new DocNumber("3"))));
        Assert.Equal("A key value cannot be empty.", empty.Errors[0].Message);
        var bin = DocumentEditPlanner.PlanCreate(Table(pkType: "B"), Item(("pk", new DocBinary([])), ("sk", new DocNumber("3"))));
        Assert.Equal(EditPlanKind.Invalid, bin.Kind);
        var ok = DocumentEditPlanner.PlanCreate(Table(pkType: "B"), Item(("pk", new DocBinary([1])), ("sk", new DocNumber("3"))));
        Assert.Equal(EditPlanKind.Create, ok.Kind);
    }

    [Fact]
    public void Delete_UsesTypedKey_AndKeyText()
    {
        var plan = DocumentEditPlanner.PlanDelete(Table(), Base(("x", new DocString("1"))));
        Assert.Equal("pk = \"a\", sk = 3", plan.KeyText);
        Assert.Equal(2, plan.Request!.Key.Attributes.Count);
        Assert.Equal(new DocNumber("3"), plan.Request.Key.Attributes[1].Value);
    }

    [Fact]
    public void Delete_BinaryKeyText_Truncated()
    {
        var t = Table(sort: false, pkType: "B");
        var small = DocumentEditPlanner.PlanDelete(t, Item(("pk", new DocBinary([0xAB, 0x01]))));
        Assert.Equal("pk = 0xab01", small.KeyText);
        var big = DocumentEditPlanner.PlanDelete(t, Item(("pk", new DocBinary(new byte[20]))));
        Assert.StartsWith("pk = 0x0000000000000000", big.KeyText);
        Assert.EndsWith("…", big.KeyText);
        Assert.NotNull(big.Request);
    }

    [Fact]
    public void Delete_MissingKey_IsErrorNotPartialKey()
    {
        var plan = DocumentEditPlanner.PlanDelete(Table(), Item(("pk", new DocString("a"))));
        Assert.Null(plan.Request);
        Assert.Single(plan.Errors);
    }

    [Fact]
    public void ApproxBytes_FollowsSizeRule_AndOverLimitWarns()
    {
        var o = Base();
        var small = DocumentEditPlanner.PlanEdit(Table(), o, Base(("ab", new DocString("xyz"))));
        // pk(2)+a(1) + sk(2)+3 -> 1 digit => 2 bytes, + ab(2)+xyz(3)
        Assert.Equal(2 + 1 + 2 + 2 + 2 + 3, small.ApproxBytes);
        Assert.Empty(small.Warnings);
        var big = DocumentEditPlanner.PlanEdit(Table(), o, Base(("b", new DocString(new string('x', 410 * 1024)))));
        Assert.Equal(EditPlanKind.Update, big.Kind);
        Assert.Contains(DocumentEditPlanner.OverLimitWarning, big.Warnings);
    }
}
