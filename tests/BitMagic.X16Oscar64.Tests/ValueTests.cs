using BitMagic.X16Oscar64.Expressions;
using BitMagic.X16Oscar64.Types;
using BitMagic.X16Oscar64.Values;
using static BitMagic.X16Oscar64.Tests.TestPrograms;

namespace BitMagic.X16Oscar64.Tests;

/// <summary>Values read from memory snapshots taken on the emulator, checked against what types.c computes.</summary>
[TestClass]
public sealed class ValueTests
{
    // main's last line: everything has run
    private static readonly Lazy<Snapshot> MainEnd = new(() => Load("main_end"));

    private static string Show(string expression, bool hex = false) => MainEnd.Value.Show(TypesO0, expression, hex);

    [TestMethod]
    public void StoppedOnMainsLastLine()
    {
        Assert.AreEqual(LineOf("return 0;"), TypesO0.LineAt(MainEnd.Value.Pc)!.Line);
    }

    [TestMethod]
    [DataRow("gChar", "252")]          // char is unsigned: -5, then ++
    [DataRow("gUChar", "49 '1'")]      // 200 + 1 + 'h', as a byte
    [DataRow("gInt", "9")]             // bigFrame(2)
    [DataRow("gUInt", "285")]          // sum of the squares 0..81
    [DataRow("gLong", "28")]           // manyParams
    [DataRow("gULong", "3000000001")]
    [DataRow("gFloat", "1.625")]       // 0.5 * 3.25
    [DataRow("gBool", "false")]
    [DataRow("sCounter", "6")]
    [DataRow("local", "1764")]
    [DataRow("lf", "1.625")]
    public void Scalars(string name, string expected) => Assert.AreEqual(expected, Show(name));

    [TestMethod]
    public void EnumWithoutMembersShowsTheNumber()
    {
        // Oscar64 wrote no members for Colour (see plan.md), so RED is just 0
        Assert.AreEqual("0", Show("gColour"));
    }

    [TestMethod]
    public void Aggregates()
    {
        Assert.AreEqual("{0, 1, 4, 9, 16, 25, 36, 49, 64, 81}", Show("gArray"));
        Assert.AreEqual("{x=9, y=-21}", Show("gPoint"));
        Assert.AreEqual("{x=8, y=10}", Show("lp"));
        Assert.AreEqual($"{{name=\"Square\", origin={{...}}, colour=5, scale=3, next={AddressOf("gPoint")}}}", Show("gShape"));
        Assert.AreEqual("\"Square\"", Show("gShape.name"));
    }

    [TestMethod]
    public void Pointers()
    {
        Assert.AreEqual(AddressOf("gInt"), Show("gPtr"));
        Assert.AreEqual(AddressOf("gInt"), Show("&gInt"));
        StringAssert.Matches(Show("gText"), new System.Text.RegularExpressions.Regex("^0x[0-9A-F]{4} \"hello\"$"));
        Assert.AreEqual("NULL", ValueFormatter.Format(CValue.Integer(CType.PointerTo(CType.Int), 0), MainEnd.Value.Memory));
    }

    [TestMethod]
    public void AUnionIsShownAsBytes()
    {
        Assert.AreEqual("[78 56 34 12]", Show("gBits"));
    }

    [TestMethod]
    public void Hex()
    {
        Assert.AreEqual("0x0009", Show("gInt", hex: true));
        Assert.AreEqual("0xFC", Show("gChar", hex: true));
        Assert.AreEqual("0xB2D05E01", Show("gULong", hex: true));
    }

    [TestMethod]
    public void StructChildren()
    {
        var m = MainEnd.Value.Memory;
        var shape = Evaluator.Evaluate("gShape", MainEnd.Value.Scope(TypesO0));

        Assert.IsTrue(ValueFormatter.HasChildren(shape));
        Assert.AreEqual(5, ValueFormatter.ChildCount(shape));
        var children = ValueFormatter.Children(shape, m);
        CollectionAssert.AreEqual(new[] { "name", "origin", "colour", "scale", "next" }, children.Select(c => c.Name).ToArray());

        var origin = children[1].Value;
        Assert.AreEqual("{x=4, y=4}", ValueFormatter.Format(origin, m));

        // a pointer to a struct expands to the struct's members
        var next = ValueFormatter.Children(children[4].Value, m);
        CollectionAssert.AreEqual(new[] { "x", "y" }, next.Select(c => c.Name).ToArray());
        Assert.AreEqual("-21", ValueFormatter.Format(next[1].Value, m));
    }

    [TestMethod]
    public void ArrayChildrenArePaged()
    {
        var m = MainEnd.Value.Memory;
        var array = Evaluator.Evaluate("gArray", MainEnd.Value.Scope(TypesO0));

        Assert.AreEqual(10, ValueFormatter.ChildCount(array));
        var page = ValueFormatter.Children(array, m, start: 8, count: 5);
        CollectionAssert.AreEqual(new[] { "[8]", "[9]" }, page.Select(c => c.Name).ToArray());
        Assert.AreEqual("81", ValueFormatter.Format(page[1].Value, m));
    }

    [TestMethod]
    public void PointerChildren()
    {
        var m = MainEnd.Value.Memory;
        var scope = MainEnd.Value.Scope(TypesO0);

        var text = ValueFormatter.Children(Evaluator.Evaluate("gText", scope), m).Single();
        Assert.AreEqual("*", text.Name);
        Assert.AreEqual("104 'h'", ValueFormatter.Format(text.Value, m));

        Assert.AreEqual("9", ValueFormatter.Format(ValueFormatter.Children(Evaluator.Evaluate("gPtr", scope), m).Single().Value, m));
        Assert.IsEmpty(ValueFormatter.Children(CValue.Integer(CType.PointerTo(CType.Int), 0), m));
    }

    [TestMethod]
    public void FastcallParameters()
    {
        // at manyParams' second line
        var s = Load("manyparams");
        Assert.AreEqual("1", s.Show(TypesO0, "a"));
        Assert.AreEqual("2", s.Show(TypesO0, "b"));
        Assert.AreEqual("3", s.Show(TypesO0, "c"));
        Assert.AreEqual("4", s.Show(TypesO0, "d"));
        Assert.AreEqual("5", s.Show(TypesO0, "e"));
        Assert.AreEqual("6", s.Show(TypesO0, "f"));
        Assert.AreEqual("7", s.Show(TypesO0, "g"));
        Assert.AreEqual("21", s.Show(TypesO0, "total"));
    }

    [TestMethod]
    public void InALoop()
    {
        // the fourth time at sum += a[i]. Even at -O0 Oscar64 moves the loop's i++ ahead of the body,
        // and the .dbj counts it as the for line, so when line 79 starts i is already one on
        var s = Load("sumarray_i3");
        Assert.AreEqual("4", s.Show(TypesO0, "i"));
        Assert.AreEqual("5", s.Show(TypesO0, "sum"));
        Assert.AreEqual("9", s.Show(TypesO0, "a[i - 1]"));
        Assert.AreEqual("10", s.Show(TypesO0, "n"));
        Assert.AreEqual(AddressOf("gArray"), s.Show(TypesO0, "a"));
        Assert.AreEqual("1", s.Show(TypesO0, "a == gArray"));
    }
}
