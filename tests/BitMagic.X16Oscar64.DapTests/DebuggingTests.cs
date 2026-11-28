using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;

namespace BitMagic.X16Oscar64.DapTests;

[TestClass]
public sealed class DebuggingTests
{
    private static int LineOf(string text, string file = "types.c")
    {
        var lines = File.ReadAllLines(Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, file));
        var index = Array.FindIndex(lines, l => l.Contains(text));
        Assert.IsGreaterThanOrEqualTo(0, index, $"'{text}' isn't in {file}");
        return index + 1;
    }

    private static void AssertAt(DapClient dap, string function, string lineText)
    {
        var top = dap.StackTrace()[0];
        Assert.AreEqual(function, top.Name, dap.OutputText);
        Assert.AreEqual(LineOf(lineText), top.Line, $"in {function}");
    }

    [TestMethod]
    public void BreakpointStopsWithTheStackAndLocals()
    {
        using var dap = DapClient.Start();
        dap.Launch(breakpointLines: [LineOf("int r = v * v;")]);

        Assert.AreEqual(StoppedEvent.ReasonValue.Breakpoint, dap.WaitForStop().Reason);
        var stack = dap.StackTrace();
        Assert.AreEqual("square", stack[0].Name);
        Assert.AreEqual(LineOf("int r = v * v;"), stack[0].Line);
        Assert.AreEqual(DapClient.TypesSource, stack[0].Source.Path, ignoreCase: true);
        Assert.AreEqual("main", stack[1].Name);
        Assert.AreEqual(LineOf("local = square(local);"), stack[1].Line);

        var locals = dap.ScopeVariables("Locals");
        Assert.AreEqual("not available: passed in registers", locals["v"].Value);
        Assert.IsTrue(locals.ContainsKey("r"));

        dap.StepOver();
        dap.WaitForStop();
        AssertAt(dap, "square", "return r;");
        Assert.AreEqual("1764", dap.ScopeVariables("Locals")["r"].Value);

        // main's locals, from its frame
        Assert.AreEqual("42", dap.ScopeVariables("Locals", frame: 1)["local"].Value);
    }

    [TestMethod]
    public void RecursionShowsEachFramesValues()
    {
        using var dap = DapClient.Start();
        dap.Launch();
        dap.SetBreakpoints(DapClient.TypesSource, new SourceBreakpoint(LineOf("if (n <= 1)")) { HitCondition = "5" });

        dap.WaitForStop();
        var stack = dap.StackTrace();
        CollectionAssert.AreEqual(new[] { "factorial", "factorial", "factorial", "factorial", "factorial", "main" }, stack.Take(6).Select(f => f.Name).ToArray());

        for (var i = 0; i < 5; i++)
        {
            Assert.AreEqual((i + 1).ToString(), dap.ScopeVariables("Locals", frame: i)["n"].Value, $"frame {i}");
            Assert.AreEqual((i + 1).ToString(), dap.Evaluate("n", stack[i].Id), $"frame {i}");
        }
    }

    [TestMethod]
    public void StepOverRunsCalls()
    {
        using var dap = DapClient.Start();
        dap.Launch(breakpointLines: [LineOf("local = square(local);")]);
        dap.WaitForStop();

        dap.StepOver();
        Assert.AreEqual(StoppedEvent.ReasonValue.Step, dap.WaitForStop().Reason);
        AssertAt(dap, "main", "gInt = factorial(5);");
        Assert.AreEqual("1764", dap.Evaluate("local"));

        dap.StepOver();
        dap.WaitForStop();
        AssertAt(dap, "main", "gLong = manyParams(");
        Assert.AreEqual("120", dap.Evaluate("gInt"));
    }

    [TestMethod]
    public void StepIntoAndOut()
    {
        using var dap = DapClient.Start();
        dap.Launch(breakpointLines: [LineOf("gInt = factorial(5);")]);
        dap.WaitForStop();

        dap.StepIn();
        dap.WaitForStop();
        AssertAt(dap, "factorial", "if (n <= 1)");
        Assert.AreEqual("5", dap.Evaluate("n"));

        dap.StepIn();
        dap.WaitForStop();
        AssertAt(dap, "factorial", "result = n * factorial(n - 1);");

        dap.StepIn();
        dap.WaitForStop();
        AssertAt(dap, "factorial", "if (n <= 1)");
        Assert.AreEqual("4", dap.Evaluate("n"));

        // out of factorial(4) into factorial(5), still on the recursive call
        dap.StepOut();
        dap.WaitForStop();
        AssertAt(dap, "factorial", "result = n * factorial(n - 1);");
        Assert.AreEqual("5", dap.Evaluate("n"));

        dap.StepOut();
        dap.WaitForStop();
        AssertAt(dap, "main", "gInt = factorial(5);");
    }

    [TestMethod]
    public void StopOnEntry()
    {
        using var dap = DapClient.Start();
        dap.Launch(settings: new JObject { ["stopOnEntry"] = true });

        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, dap.WaitForStop().Reason);
        Assert.AreEqual("main", dap.StackTrace()[0].Name);
    }

    [TestMethod]
    public void WatchesAndChangingVariables()
    {
        using var dap = DapClient.Start();
        dap.Launch(breakpointLines: [LineOf("return 0;")]);
        dap.WaitForStop();

        Assert.AreEqual("-21", dap.Evaluate("gShape.next->y"));
        Assert.AreEqual("22", dap.Evaluate("gArray[2] + gArray[3] * 2"));

        var array = dap.EvaluateFull("gArray");
        Assert.AreEqual("{0, 1, 4, 9, 16, 25, 36, 49, 64, 81}", array.Result);
        Assert.AreEqual(10, array.IndexedVariables);
        var page = dap.Variables(array.VariablesReference, start: 8, count: 2);
        CollectionAssert.AreEqual(new[] { "[8]", "[9]" }, page.Select(v => v.Name).ToArray());
        Assert.AreEqual("gArray[9]", page[1].EvaluateName);

        var frame = dap.StackTrace()[0];
        var globals = dap.Scopes(frame.Id).Single(s => s.Name == "Globals").VariablesReference;
        Assert.AreEqual("1234", dap.SetVariable(globals, "gInt", "1234").Value);
        Assert.AreEqual("1234", dap.Evaluate("gInt"));

        var shape = dap.Variables(globals).Single(v => v.Name == "gShape");
        var next = dap.Variables(shape.VariablesReference).Single(v => v.Name == "next");
        var y = dap.Variables(next.VariablesReference).Single(v => v.Name == "y");
        Assert.AreEqual("gShape.next->y", y.EvaluateName);
        Assert.AreEqual("-21", y.Value);

        var error = Assert.ThrowsExactly<Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.ProtocolException>(() => dap.Evaluate("gShape.nope"));
        StringAssert.Contains(error.Message, "has no member 'nope'");
    }

    [TestMethod]
    public void ConditionalBreakpoint()
    {
        using var dap = DapClient.Start();
        dap.Launch();
        dap.SetBreakpoints(DapClient.TypesSource, new SourceBreakpoint(LineOf("sum += a[i];")) { Condition = "i == 5" });

        dap.WaitForStop();
        Assert.AreEqual("5", dap.Evaluate("i"));
        Assert.AreEqual("16", dap.Evaluate("a[i - 1]")); // i++ has already happened, see plan.md
    }

    [TestMethod]
    public void LogPointAndProgramEnd()
    {
        using var dap = DapClient.Start();
        dap.Launch(settings: new JObject { ["onProgramEnd"] = "terminate" });
        dap.SetBreakpoints(DapClient.TypesSource, new SourceBreakpoint(LineOf("calls++;")) { LogMessage = "calls={calls}" });

        Assert.IsTrue(dap.WaitForTerminate(), dap.OutputText);
        StringAssert.Contains(dap.OutputText, "calls=0");
        StringAssert.Contains(dap.OutputText, "calls=2");
        StringAssert.Contains(dap.OutputText, "The program has finished.");
    }

    [TestMethod]
    public void StepIntoAssemblerHandsOverToTheCpu()
    {
        using var dap = DapClient.Start();
        dap.Launch("asm_o0");
        var asm = Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, "asm.c");
        dap.SetBreakpoints(asm, LineOf("jsr bump", "asm.c"));
        dap.WaitForStop();
        Assert.AreEqual("callBump", dap.StackTrace()[0].Name);

        // into bump, which has no lines: stopped on its first instruction, shown with the C caller under it
        dap.StepIn();
        dap.WaitForStop();
        var stack = dap.StackTrace();
        StringAssert.StartsWith(stack[0].Name, "bump");
        Assert.IsNull(stack[0].Source);
        Assert.AreEqual("callBump", stack[1].Name);
        Assert.AreEqual("0", dap.Evaluate("gCounter"));

        // X16D steps the CPU from here: one INC
        dap.StepIn();
        dap.WaitForStop();
        Assert.AreEqual("1", dap.Evaluate("gCounter"));
    }

    [TestMethod]
    public void StopsOnBrkAtTheCLine()
    {
        using var dap = DapClient.Start();
        dap.Launch("brk_o0");

        var stop = dap.WaitForStop();
        var stack = dap.StackTrace();
        var brk = Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, "brk.c");

        Assert.AreEqual(StoppedEvent.ReasonValue.Exception, stop.Reason);
        Assert.AreEqual("crash", stack[0].Name);
        Assert.AreEqual(LineOf("__asm { brk }", "brk.c"), stack[0].Line);
        Assert.AreEqual("main", stack[1].Name);
        Assert.AreEqual("7", dap.Evaluate("gValue"));
    }

    [TestMethod]
    public void LiveRequest()
    {
        using var dap = DapClient.Start();
        dap.Launch(breakpointLines: [LineOf("return 0;")]);
        dap.WaitForStop();

        var live = dap.ModeRequest("live")!;
        Assert.IsTrue(live.Value<bool>("running"));
        Assert.AreEqual("main", live.Value<string>("function"));
        Assert.AreEqual(LineOf("return 0;"), live.Value<int>("sourceLine"));
        var globals = live["globals"]!.ToDictionary(g => g.Value<string>("name")!, g => g.Value<string>("value"));
        Assert.AreEqual("9", globals["gInt"]);
        Assert.IsFalse(globals.ContainsKey("giocharmap"), "the library's globals aren't shown");
    }

    [TestMethod]
    public void BytecodeIsWarnedAboutAndNativeFunctionsStillWork()
    {
        using var dap = DapClient.Start();
        var mixed = Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, "mixed.c");
        dap.Launch("mixed_bc");

        var response = dap.SetBreakpoints(mixed, LineOf("int r = a + b;", "mixed.c"), LineOf("int r = a * b;", "mixed.c"));
        Assert.IsTrue(response.Breakpoints[0].Verified);
        Assert.IsFalse(response.Breakpoints[1].Verified);
        StringAssert.Contains(response.Breakpoints[1].Message, "bytecode");

        dap.WaitForStop();
        Assert.AreEqual("nativeAdd", dap.StackTrace()[0].Name);
        Assert.AreEqual("6", dap.Evaluate("a"));
        StringAssert.Contains(dap.OutputText, "bytecodeMul");
    }
}
