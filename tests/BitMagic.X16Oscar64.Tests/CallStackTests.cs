using BitMagic.X16Oscar64.Expressions;
using static BitMagic.X16Oscar64.Tests.TestPrograms;

namespace BitMagic.X16Oscar64.Tests;

[TestClass]
public sealed class CallStackTests
{
    private static long Value(Snapshot s, StackFrame frame, string expression) =>
        Evaluator.Evaluate(expression, new ScopeContext(TypesO0, s.Memory, frame)).AsInteger(s.Memory);

    [TestMethod]
    public void RecursionOnTheSoftwareStack()
    {
        // stopped at the first line of factorial(1), five calls deep
        var s = Load("factorial_depth5");
        var frames = CallStack.Walk(TypesO0, s.Memory, s.Pc, s.Sp);

        var c = frames.Where(f => f.IsSource).ToList();
        CollectionAssert.AreEqual(new[] { "factorial", "factorial", "factorial", "factorial", "factorial", "main" }, c.Select(f => f.Function!.Name).ToArray());

        // each frame finds its own n
        for (var i = 0; i < 5; i++)
            Assert.AreEqual(i + 1, Value(s, c[i], "n"), $"frame {i}");

        // callers are on the recursive call, main on its call
        Assert.AreEqual(LineOf("if (n <= 1)"), c[0].Line!.Line);
        Assert.IsTrue(c.Skip(1).Take(4).All(f => f.Line!.Line == LineOf("result = n * factorial(n - 1);")));
        Assert.AreEqual(LineOf("gInt = factorial(5);"), c[5].Line!.Line);

        // main's locals are at fixed addresses: square has already run
        Assert.AreEqual(42 * 42, Value(s, c[5], "local"));
    }

    [TestMethod]
    public void RecursionWithAFramePointer()
    {
        // stopped in bigFrame(0), three calls deep, after buf[299] = n + 1
        var s = Load("bigframe_depth3");
        var c = CallStack.Walk(TypesO0, s.Memory, s.Pc, s.Sp).Where(f => f.IsSource).ToList();

        CollectionAssert.AreEqual(new[] { "bigFrame", "bigFrame", "bigFrame", "main" }, c.Select(f => f.Function!.Name).ToArray());
        for (var i = 0; i < 3; i++)
        {
            Assert.AreEqual(i, Value(s, c[i], "n"), $"frame {i}");
            Assert.AreEqual(i, Value(s, c[i], "buf[0]"), $"frame {i}");
            Assert.AreEqual(i + 1, Value(s, c[i], "buf[299]"), $"frame {i}");
        }
    }

    [TestMethod]
    public void AFunctionCalledFromMain()
    {
        var s = Load("nested");
        var c = CallStack.Walk(TypesO0, s.Memory, s.Pc, s.Sp).Where(f => f.IsSource).ToList();

        CollectionAssert.AreEqual(new[] { "nested", "main" }, c.Select(f => f.Function!.Name).ToArray());
        Assert.AreEqual(LineOf("gInt += outer;"), c[0].Line!.Line);
        Assert.AreEqual(LineOf("nested(3);"), c[1].Line!.Line);
    }

    [TestMethod]
    public void TheStackEndsInTheStartupCode()
    {
        var s = Load("main_end");
        var frames = CallStack.Walk(TypesO0, s.Memory, s.Pc, s.Sp);

        Assert.AreEqual("main", frames[0].Function!.Name);
        // main is called from crt.c's startup, which has no lines, then the walk stops
        Assert.HasCount(2, frames);
        Assert.IsFalse(frames[1].IsSource);
        Assert.AreEqual("startup", TypesO0.MemoryObjectAt(frames[1].Pc)!.Name);
    }
}
