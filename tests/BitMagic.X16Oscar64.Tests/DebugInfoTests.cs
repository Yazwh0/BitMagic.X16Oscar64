using BitMagic.X16Oscar64.Code;
using BitMagic.X16Oscar64.Types;
using static BitMagic.X16Oscar64.Tests.TestPrograms;

namespace BitMagic.X16Oscar64.Tests;

[TestClass]
public sealed class DebugInfoTests
{
    private static FunctionInfo Function(string name) => TypesO0.Functions.Single(f => f.Name == name);

    [TestMethod]
    public void FunctionsAreInAddressOrderAndFoundByAddress()
    {
        var functions = TypesO0.Functions;
        for (var i = 1; i < functions.Count; i++)
            Assert.IsGreaterThanOrEqualTo(functions[i - 1].End, functions[i].Start);

        var square = Function("square");
        Assert.AreSame(square, TypesO0.FunctionAt(square.Start));
        Assert.AreSame(square, TypesO0.FunctionAt(square.End - 1));
        Assert.AreNotSame(square, TypesO0.FunctionAt(square.End));
    }

    [TestMethod]
    public void LineAtAnAddress()
    {
        var factorial = Function("factorial");

        // the prologue, before the first line, has no line
        Assert.IsGreaterThan(factorial.Start, factorial.FirstLineAddress);
        Assert.IsNull(TypesO0.LineAt(factorial.Start));

        var first = TypesO0.LineAt(factorial.FirstLineAddress);
        Assert.IsNotNull(first);
        Assert.AreEqual(LineOf("if (n <= 1)"), first.Line);
        Assert.AreSame(factorial, first.Function);
        Assert.AreSame(first, TypesO0.LineStartingAt(factorial.FirstLineAddress));
        Assert.IsNull(TypesO0.LineStartingAt(factorial.FirstLineAddress + 1));
    }

    [TestMethod]
    public void ALoopLineHasMoreThanOneRange()
    {
        // for (...) has its test and its increment in different places
        var ranges = TypesO0.RangesForLine(TypesSource, LineOf("for (char i = 0"));

        Assert.HasCount(2, ranges);
        Assert.IsLessThan(ranges[1].Start, ranges[0].Start);
        Assert.IsTrue(ranges.All(r => r.Function.Name == "sumArray"));
    }

    [TestMethod]
    public void RangesThatFollowOnAreMerged()
    {
        foreach (var source in TypesO0.SourceFiles)
            foreach (var line in TypesO0.LinesWithCode(source))
            {
                var ranges = TypesO0.RangesForLine(source, line);
                for (var i = 1; i < ranges.Count; i++)
                    Assert.IsFalse(ranges[i - 1].End == ranges[i].Start && ranges[i - 1].Function == ranges[i].Function, $"{source}:{line}");
            }
    }

    [TestMethod]
    public void SourcesMatchByFileNameWhenThePathDiffers()
    {
        var line = LineOf("int r = v * v;");

        Assert.IsNotEmpty(TypesO0.RangesForLine(@"D:\Elsewhere\types.c", line));
        Assert.IsNotEmpty(TypesO0.RangesForLine(TypesSource.ToUpperInvariant().Replace('/', '\\'), line));
        Assert.IsEmpty(TypesO0.RangesForLine("other.c", line));
        Assert.IsEmpty(TypesO0.RangesForLine(TypesSource, LineOf("// globals")));
    }

    [TestMethod]
    public void ParametersAndLocals()
    {
        var many = Function("manyParams");
        CollectionAssert.AreEqual(new[] { "a", "b", "c", "d", "e", "f", "g" }, many.Parameters.Select(p => p.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "total" }, many.Locals.Select(p => p.Name).ToArray());

        // packed by byte from $2D, as the .dbj says, and checked on the emulator. g doesn't fit in the
        // 12 bytes to $38, so it's in sstack, although the .dbj says $39
        var addresses = many.Parameters.Select(p => ((AbsoluteLocation)p.Location).Address).ToArray();
        var sstack = TypesO0.MemoryMap.Single(m => m.Name == "sstack").Start;
        CollectionAssert.AreEqual(new[] { 0x2d, 0x2e, 0x30, 0x34, 0x35, 0x37, sstack }, addresses);
        Assert.AreEqual("long", many.Locals[0].Type.DisplayName);
        Assert.AreEqual("float", many.Parameters[6].Type.DisplayName);
    }

    [TestMethod]
    public void LocalsInScopeFollowTheirBlocks()
    {
        var nested = Function("nested");

        string[] At(string text) => nested.VariablesInScope(LineOf(text)).Select(v => v.Name).ToArray();

        CollectionAssert.AreEqual(new[] { "depth", "outer" }, At("int outer = depth * 2;"));
        CollectionAssert.AreEqual(new[] { "depth", "outer", "inner", "innermost" }, At("gInt = innermost;"));
        CollectionAssert.AreEqual(new[] { "depth", "outer", "inner" }, At("gInt += inner;"));
        CollectionAssert.AreEqual(new[] { "depth", "outer" }, At("gInt += outer;"));
    }

    [TestMethod]
    public void StaticsInAFunctionBelongToIt()
    {
        var counter = Function("counter");
        var calls = counter.Statics.Single();

        Assert.AreEqual("calls", calls.Name);
        Assert.AreEqual(VariableKind.Static, calls.Kind);
        Assert.AreSame(counter, calls.Function);

        var sCounter = TypesO0.Globals.Single(g => g.Name == "sCounter");
        Assert.AreEqual(VariableKind.Global, sCounter.Kind);

        // visible in counter, not elsewhere
        Assert.IsNotNull(TypesO0.Lookup("calls", counter, LineOf("calls++;")));
        Assert.IsNull(TypesO0.Lookup("calls", Function("main"), LineOf("counter();")));
    }

    [TestMethod]
    public void InnermostNameWins()
    {
        var main = Function("main");
        var local = TypesO0.Lookup("local", main, LineOf("local = square(local);"));
        Assert.IsNotNull(local);
        Assert.AreEqual(VariableKind.Local, local.Kind);

        Assert.AreEqual(VariableKind.Global, TypesO0.Lookup("gInt", main, LineOf("gInt = factorial(5);"))!.Kind);
    }

    [TestMethod]
    public void AOneParameterFunctionTakesItInRegisters()
    {
        // the .dbj says $2D, but square and nested are called with LDA/LDX and never read $2D
        Assert.IsInstanceOfType<RegisterLocation>(Function("square").Parameters.Single().Location);
        Assert.IsInstanceOfType<RegisterLocation>(Function("nested").Parameters.Single().Location);

        Assert.IsTrue(Function("manyParams").Parameters.All(p => p.Location is AbsoluteLocation));
        Assert.IsTrue(Function("sumArray").Parameters.All(p => p.Location is AbsoluteLocation));
        Assert.IsTrue(Function("movePoint").Parameters.All(p => p.Location is AbsoluteLocation));
    }

    [TestMethod]
    public void StackAndFrameVariables()
    {
        var factorial = Function("factorial");
        Assert.AreEqual(new PointerRelativeLocation(ZeroPage.Stack, 8), factorial.Parameters.Single().Location);
        Assert.AreEqual(new PointerRelativeLocation(ZeroPage.Stack, 4), factorial.Locals.Single().Location);

        var bigFrame = Function("bigFrame");
        Assert.AreEqual(new PointerRelativeLocation(ZeroPage.Locals, 302), bigFrame.Parameters.Single().Location);
        Assert.AreEqual("char[300]", bigFrame.Locals.Single().Type.DisplayName);
    }

    [TestMethod]
    public void PrologueFrameSizes()
    {
        Assert.AreEqual(new Prologue(6, false, 0), Function("factorial").Prologue);

        // $130 for the frame, then 4 more after setting FP = SP + 4; the caller's FP is saved at FP - 2
        Assert.AreEqual(new Prologue(0x134, true, -2), Function("bigFrame").Prologue);

        Assert.AreEqual(Prologue.None, Function("square").Prologue);

        // main keeps 4 bytes of stack for printf's arguments
        Assert.AreEqual(new Prologue(4, false, 0), Function("main").Prologue);
    }

    [TestMethod]
    public void Types()
    {
        var shape = TypesO0.Types.Named("Shape")!;
        Assert.AreEqual(TypeKind.Struct, shape.Kind);
        Assert.AreEqual(19, shape.Size);
        CollectionAssert.AreEqual(new[] { "name", "origin", "colour", "scale", "next" }, shape.Members.Select(m => m.Name).ToArray());
        Assert.AreEqual("char[8]", shape.Member("name")!.Type.DisplayName);
        Assert.AreEqual("struct Point", shape.Member("origin")!.Type.DisplayName);
        Assert.AreEqual(8, shape.Member("origin")!.Offset);
        Assert.AreEqual("struct Point*", shape.Member("next")!.Type.DisplayName);

        // Oscar64 writes no members for a union, so it's only bytes
        var bits = TypesO0.Types.Named("Bits")!;
        Assert.AreEqual(TypeKind.Opaque, bits.Kind);
        Assert.AreEqual(4, bits.Size);

        var charMap = TypesO0.Types.Named("IOCharMap")!;
        Assert.AreEqual(TypeKind.Enum, charMap.Kind);
        Assert.HasCount(4, charMap.EnumMembers);
    }

    [TestMethod]
    public void GlobalTypeNames()
    {
        string TypeOf(string name) => TypesO0.Globals.Single(g => g.Name == name).Type.DisplayName;

        Assert.AreEqual("char", TypeOf("gChar")); // char is unsigned in Oscar64
        Assert.AreEqual("char", TypeOf("gUChar"));
        Assert.AreEqual("int", TypeOf("gInt"));
        Assert.AreEqual("unsigned int", TypeOf("gUInt"));
        Assert.AreEqual("unsigned long", TypeOf("gULong"));
        Assert.AreEqual("bool", TypeOf("gBool"));
        Assert.AreEqual("enum Colour", TypeOf("gColour"));
        Assert.AreEqual("int[10]", TypeOf("gArray"));
        Assert.AreEqual("int*", TypeOf("gPtr"));
        Assert.AreEqual("char*", TypeOf("gText"));
        Assert.AreEqual("Bits", TypeOf("gBits"));
    }

    [TestMethod]
    public void OptimisedBuildLosesFunctionsAndLocals()
    {
        Assert.IsNull(TypesO2.Functions.FirstOrDefault(f => f.Name == "square"));
        Assert.IsEmpty(TypesO2.Functions.Single(f => f.Name == "main").Locals);
    }

    [TestMethod]
    public void BytecodeFunctionsHaveNoLines()
    {
        var bytecode = MixedBc.Functions.Where(f => f.IsBytecode && f.Source.EndsWith("mixed.c")).Select(f => f.Name).Order().ToArray();
        CollectionAssert.AreEqual(new[] { "bytecodeMul", "main" }, bytecode);

        var native = MixedBc.Functions.Single(f => f.Name == "nativeAdd");
        Assert.IsFalse(native.IsBytecode);
        Assert.IsNotEmpty(native.Lines);
    }
}
