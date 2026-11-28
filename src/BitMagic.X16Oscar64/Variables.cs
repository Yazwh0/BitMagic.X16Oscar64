using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Types;

namespace BitMagic.X16Oscar64;

public enum VariableKind
{
    Global,
    /// <summary>A <c>static</c> inside a function: absolute, but only visible in that function.</summary>
    Static,
    Parameter,
    Local,
}

/// <summary>Where a variable lives.</summary>
public abstract record VariableLocation
{
    /// <summary>The address in a frame, or null if it isn't in memory.</summary>
    public abstract int? Resolve(FrameContext frame);
}

/// <summary>A fixed address: globals, statics, fastcall parameters and placed locals.</summary>
public sealed record AbsoluteLocation(int Address) : VariableLocation
{
    public override int? Resolve(FrameContext frame) => Address;
}

/// <summary>An offset from the pointer at a zero page address (Oscar64's stack <c>$43</c> or frame <c>$45</c> pointer).</summary>
public sealed record PointerRelativeLocation(int PointerAddress, int Offset) : VariableLocation
{
    public override int? Resolve(FrameContext frame) => (frame.Pointer(PointerAddress) + Offset) & 0xffff;
}

/// <summary>
/// A parameter Oscar64 passes in A/X although the .dbj gives it a zero page address: the function's
/// code never touches that address. Its value is only in the registers at the function's entry.
/// </summary>
public sealed record RegisterLocation : VariableLocation
{
    public override int? Resolve(FrameContext frame) => null;
}

public sealed class VariableInfo
{
    public required string Name { get; init; }
    public required CType Type { get; init; }
    public required VariableLocation Location { get; init; }
    public required VariableKind Kind { get; init; }
    /// <summary>The function a parameter, local or static belongs to.</summary>
    public FunctionInfo? Function { get; init; }
    /// <summary>The first and last line a local is in scope for.</summary>
    public int? Enter { get; init; }
    public int? Leave { get; init; }
    /// <summary>Where it's declared, from its first reference.</summary>
    public string? Source { get; init; }
    public int DeclarationLine { get; init; }

    public bool InScopeAt(int line) => Enter is not int enter || (line >= enter && line <= (Leave ?? int.MaxValue));

    public override string ToString() => $"{Type.DisplayName} {Name}";
}

/// <summary>
/// The values of the zero page pointers locals are found from, for one frame. For the top frame
/// they're read from memory; for callers <see cref="CallStack"/> works them out.
/// </summary>
public sealed class FrameContext
{
    private readonly Dictionary<int, int> _pointers;
    private readonly IMemoryReader? _memory;

    /// <summary>The pointers are read from memory as they are now: the top frame.</summary>
    public FrameContext(IMemoryReader memory)
    {
        _memory = memory;
        _pointers = new();
    }

    /// <summary>Given pointer values; anything else is read from <paramref name="memory"/> if given.</summary>
    public FrameContext(IReadOnlyDictionary<int, int> pointers, IMemoryReader? memory = null)
    {
        _pointers = new(pointers);
        _memory = memory;
    }

    public int Pointer(int zeroPageAddress) =>
        _pointers.TryGetValue(zeroPageAddress, out var v) ? v : _memory?.ReadWord(zeroPageAddress) ?? 0;

    public int StackPointer => Pointer(Code.ZeroPage.Stack);
    public int FramePointer => Pointer(Code.ZeroPage.Locals);
}
