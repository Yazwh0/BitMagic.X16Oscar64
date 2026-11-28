using BitMagic.X16Oscar64.Expressions;
using BitMagic.X16Oscar64.Memory;
using static BitMagic.X16Oscar64.Tests.TestPrograms;

namespace BitMagic.X16Oscar64.Tests;

[TestClass]
public sealed class ExpressionTests
{
    private static readonly Lazy<Snapshot> MainEnd = new(() => Load("main_end"));

    private static string Show(string expression) => MainEnd.Value.Show(TypesO0, expression);

    [TestMethod]
    [DataRow("gArray[3]", "9")]
    [DataRow("gArray[2] + gArray[3] * 2", "22")]
    [DataRow("(gArray[2] + gArray[3]) * 2", "26")]
    [DataRow("gShape.origin.x", "4")]
    [DataRow("gShape.next->y", "-21")]
    [DataRow("(*gShape.next).x", "9")]
    [DataRow("*gPtr", "9")]
    [DataRow("&gPoint == gShape.next", "1")]
    [DataRow("gText[1]", "101 'e'")]
    [DataRow("*(gText + 4)", "111 'o'")]
    [DataRow("*(gArray + 1)", "1")]
    [DataRow("&gArray[5] - &gArray[2]", "3")]
    [DataRow("gShape.name[0]", "83 'S'")]
    [DataRow("lp.x + lp.y", "18")]
    public void NamesMembersAndPointers(string expression, string expected) => Assert.AreEqual(expected, Show(expression));

    [TestMethod]
    [DataRow("sizeof(gShape)", "19")]
    [DataRow("sizeof(struct Point)", "4")]
    [DataRow("sizeof gArray", "20")]
    [DataRow("sizeof(long)", "4")]
    [DataRow("sizeof(int)", "2")]
    [DataRow("sizeof(char*)", "2")]
    public void Sizeof(string expression, string expected) => Assert.AreEqual(expected, Show(expression));

    [TestMethod]
    [DataRow("(unsigned char)gUInt", "29")]
    [DataRow("(char)300", "44 ','")]
    [DataRow("(signed char)200", "-56")]
    [DataRow("(int)gFloat", "1")]
    [DataRow("(float)gInt / 2", "4.5")]
    [DataRow("(long)gInt * 10000", "90000")]
    [DataRow("((struct Point*)gShape.next)->x", "9")]
    [DataRow("(struct Point*)gShape.next == &gPoint", "1")]
    [DataRow("*(unsigned int*)&gULong", "24065")]
    public void Casts(string expression, string expected) => Assert.AreEqual(expected, Show(expression));

    [TestMethod]
    [DataRow("-gUInt", "65251")]           // unsigned int wraps at 16 bits
    [DataRow("gUInt > -1", "0")]           // -1 becomes 65535
    [DataRow("gInt > -1", "1")]
    [DataRow("32767 + 1", "-32768")]       // int is 16 bits
    [DataRow("65535", "65535")]            // a long
    [DataRow("40000u + 40000u", "14464")]  // unsigned int
    [DataRow("1 << 15", "-32768")]
    [DataRow("(unsigned)1 << 15", "32768")]
    [DataRow("-7 / 2", "-3")]
    [DataRow("-7 % 3", "-1")]
    [DataRow("gLong * 2", "56")]
    [DataRow("gULong + 1", "3000000002")]
    [DataRow("gChar + 1", "253")]          // char promotes to int
    [DataRow("~0", "-1")]
    [DataRow("0x10 + $10 + 0b11 + 010", "43")]
    [DataRow("'A'", "65")]
    [DataRow("'\\n'", "10")]
    public void IntegerRules(string expression, string expected) => Assert.AreEqual(expected, Show(expression));

    [TestMethod]
    [DataRow("gFloat * 2", "3.25")]
    [DataRow("gFloat + 1", "2.625")]
    [DataRow("lf * 4", "6.5")]
    [DataRow("gFloat > 1", "1")]
    [DataRow("1.5e1", "15")]
    [DataRow("-gFloat", "-1.625")]
    public void Floats(string expression, string expected) => Assert.AreEqual(expected, Show(expression));

    [TestMethod]
    [DataRow("gBool || gInt", "1")]
    [DataRow("gBool && nosuchthing", "0")]  // short circuits
    [DataRow("!gBool", "1")]
    [DataRow("gInt == 9 && gUInt == 285", "1")]
    [DataRow("gInt ? 2 : 3", "2")]
    [DataRow("gPtr != 0", "1")]
    [DataRow("gPtr == NULL", "0")]
    [DataRow("IOCHM_ASCII", "IOCHM_ASCII")]
    [DataRow("IOCHM_ASCII + 1", "2")]
    public void LogicAndConstants(string expression, string expected) => Assert.AreEqual(expected, Show(expression));

    [TestMethod]
    [DataRow("gInt.x", "'.' needs a struct, not 'int'.")]
    [DataRow("gShape->x", "'->' needs a pointer to a struct, not 'struct Shape'.")]
    [DataRow("gShape.next.x", "'.' needs a struct, not 'struct Point*' (use '->').")]
    [DataRow("gShape.nope", "'struct Shape' has no member 'nope'.")]
    [DataRow("gBits.l", "The debug information doesn't describe the members of 'Bits'.")]
    [DataRow("nosuch", "'nosuch' isn't known here.")]
    [DataRow("calls", "'calls' isn't known here.")] // counter's static
    [DataRow("1 / 0", "Division by zero.")]
    [DataRow("*gInt", "'*' needs a pointer, not 'int'.")]
    [DataRow("gArray[", "Expected a value.")]
    [DataRow("gInt gInt", "Unexpected 'gInt' at 6.")]
    [DataRow("gInt = 3", "Unexpected '=' at 6.")]
    [DataRow("(struct Nope*)0", "Unknown type 'struct Nope'.")]
    [DataRow("12abc", "Bad number at 1.")]
    public void Errors(string expression, string message)
    {
        var scope = MainEnd.Value.Scope(TypesO0); // outside the lambda, so a missing snapshot is inconclusive
        var e = Assert.ThrowsExactly<EvaluationException>(() => Evaluator.Evaluate(expression, scope));
        Assert.AreEqual(message, e.Message);
    }

    [TestMethod]
    public void AParameterInRegistersSaysSo()
    {
        var square = TypesO0.Functions.Single(f => f.Name == "square");
        var scope = new ScopeContext(TypesO0, MainEnd.Value.Memory, square, LineOf("return r;"));

        var e = Assert.ThrowsExactly<EvaluationException>(() => Evaluator.Evaluate("v", scope));
        Assert.AreEqual("'v' was passed in registers and isn't kept in memory.", e.Message);
    }

    [TestMethod]
    public void Assignment()
    {
        var memory = new ArrayMemory((byte[])MainEnd.Value.Memory.Data.Clone());
        var scope = new ScopeContext(TypesO0, memory, TypesO0.FunctionAt(MainEnd.Value.Pc), LineOf("return 0;"));

        void Set(string target, string value) =>
            Evaluator.Assign(Evaluator.Evaluate(target, scope), Evaluator.Evaluate(value, scope), memory);
        string Get(string expression) => Values.ValueFormatter.Format(Evaluator.Evaluate(expression, scope), memory);

        Set("gInt", "1234");
        Assert.AreEqual("1234", Get("gInt"));

        Set("gFloat", "2");
        Assert.AreEqual("2", Get("gFloat"));

        Set("lp.y", "-5");
        Assert.AreEqual("{x=8, y=-5}", Get("lp"));

        Set("gArray[9]", "gArray[1] + 100");
        Assert.AreEqual("101", Get("gArray[9]"));

        Set("gShape.next->x", "70000"); // truncated to int
        Assert.AreEqual("4464", Get("gPoint.x"));

        Set("gUChar", "-1");
        Assert.AreEqual("255", Get("gUChar"));

        Set("gPoint", "lp");
        Assert.AreEqual("{x=8, y=-5}", Get("gPoint"));

        Assert.ThrowsExactly<EvaluationException>(() => Set("gArray", "gArray"));
        Assert.ThrowsExactly<EvaluationException>(() => Set("1", "2"));
        Assert.ThrowsExactly<EvaluationException>(() => Set("gPoint", "gShape"));
    }
}
