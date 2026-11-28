using System.Globalization;
using BitMagic.X16Oscar64.Expressions;
using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Values;

namespace BitMagic.X16Oscar64.Tests;

/// <summary>
/// The test programs in tests/programs and memory snapshots taken on the BitMagic emulator at line
/// starts (64K as the CPU sees it, plus registers), both made by the TestData tool before the build.
/// </summary>
internal static class TestPrograms
{
    private static string Folder => Path.Combine(AppContext.BaseDirectory, "programs");

    private static readonly Lazy<DebugInfo> TypesO0Info = new(() => DebugInfo.Load(Path.Combine(Folder, "out", "types_o0.dbj")));
    private static readonly Lazy<DebugInfo> TypesO2Info = new(() => DebugInfo.Load(Path.Combine(Folder, "out", "types_o2.dbj")));
    private static readonly Lazy<DebugInfo> MixedBcInfo = new(() => DebugInfo.Load(Path.Combine(Folder, "out", "mixed_bc.dbj")));

    public static DebugInfo TypesO0 => TypesO0Info.Value;
    public static DebugInfo TypesO2 => TypesO2Info.Value;
    public static DebugInfo MixedBc => MixedBcInfo.Value;

    public static string TypesSource => Path.Combine(Folder, "types.c");

    /// <summary>The line number of the first line in types.c containing <paramref name="text"/>.</summary>
    public static int LineOf(string text)
    {
        var lines = File.ReadAllLines(TypesSource);
        var index = Array.FindIndex(lines, l => l.Contains(text));
        Assert.IsGreaterThanOrEqualTo(0, index, $"'{text}' isn't in types.c");
        return index + 1;
    }

    /// <summary>A global's address in types_o0, as the formatter shows a pointer to it (eg <c>0x22CE</c>).</summary>
    public static string AddressOf(string global) =>
        $"0x{((AbsoluteLocation)TypesO0.Globals.Single(g => g.Name == global).Location).Address:X4}";

    public static Snapshot Load(string name) => new(Path.Combine(Folder, "snapshots", name));
}

internal sealed class Snapshot
{
    public ArrayMemory Memory { get; }
    public int Pc { get; }
    public int Sp { get; }

    public Snapshot(string pathWithoutExtension)
    {
        if (!File.Exists(pathWithoutExtension + ".bin"))
            Assert.Inconclusive($"No snapshot '{Path.GetFileName(pathWithoutExtension)}': the TestData tool needs a ROM to take them. Set X16_ROM_DIR to a folder with rom.bin and basic.sym.");

        Memory = new ArrayMemory(File.ReadAllBytes(pathWithoutExtension + ".bin"));
        var regs = File.ReadAllText(pathWithoutExtension + ".regs")
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(r => r.Split('='))
            .ToDictionary(r => r[0], r => int.Parse(r[1], NumberStyles.HexNumber));
        Pc = regs["PC"];
        Sp = regs["SP"];
    }

    /// <summary>Names as seen in the top frame.</summary>
    public ScopeContext Scope(DebugInfo info)
    {
        var line = info.LineAt(Pc);
        return new ScopeContext(info, Memory, info.FunctionAt(Pc), line?.Line ?? 0);
    }

    public string Show(DebugInfo info, string expression, bool hex = false) =>
        ValueFormatter.Format(Evaluator.Evaluate(expression, Scope(info)), Memory, hex);

    public long Integer(DebugInfo info, string expression) =>
        Evaluator.Evaluate(expression, Scope(info)).AsInteger(Memory);
}
