using BitMagic.X16Oscar64.Code;
using BitMagic.X16Oscar64.Types;

namespace BitMagic.X16Oscar64;

/// <summary>The code for (part of) a source line. <see cref="End"/> is exclusive.</summary>
public sealed record LineRange(int Start, int End, string Source, int Line, FunctionInfo Function)
{
    public bool Contains(int address) => address >= Start && address < End;
}

public sealed class FunctionInfo
{
    public required string Name { get; init; }
    /// <summary>Oscar64's full name with the signature, eg <c>square(i16)->i16</c>.</summary>
    public required string XName { get; init; }
    public required int Start { get; init; }
    /// <summary>Exclusive.</summary>
    public required int End { get; init; }
    public required string Source { get; init; }
    public required int Line { get; init; }
    public CType? Type { get; init; }

    /// <summary>The line ranges in address order. A line can have several, and they aren't in source order.</summary>
    public IReadOnlyList<LineRange> Lines { get; internal set; } = [];
    public IReadOnlyList<VariableInfo> Parameters { get; internal set; } = [];
    public IReadOnlyList<VariableInfo> Locals { get; internal set; } = [];
    public IReadOnlyList<VariableInfo> Statics { get; internal set; } = [];
    public Prologue Prologue { get; internal set; } = Prologue.None;

    /// <summary>No line information: a bytecode function (in a <c>-bc</c> build), which isn't supported.</summary>
    public bool IsBytecode => Lines.Count == 0;

    /// <summary>Where the function's first line starts, after the prologue; <see cref="Start"/> if it has no lines.</summary>
    public int FirstLineAddress => Lines.Count > 0 ? Lines[0].Start : Start;

    /// <summary>The last source line with code; the function's own line if it has none.</summary>
    public int LastLine => Lines.Count > 0 ? Lines.Max(l => l.Line) : Line;

    public bool Contains(int address) => address >= Start && address < End;

    /// <summary>The parameters, then the locals in scope at <paramref name="line"/>, innermost last.</summary>
    public IEnumerable<VariableInfo> VariablesInScope(int line) =>
        Parameters.Concat(Locals.Where(v => v.InScopeAt(line)).OrderBy(v => v.Enter ?? 0));

    public override string ToString() => XName.Length > 0 ? XName : Name;
}
