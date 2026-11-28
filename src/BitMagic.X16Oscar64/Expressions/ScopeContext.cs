using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Types;
using BitMagic.X16Oscar64.Values;

namespace BitMagic.X16Oscar64.Expressions;

/// <summary>Names as C sees them at a line in a frame: locals in scope, parameters, the function's statics, globals, then enum constants.</summary>
public sealed class ScopeContext : IEvaluationContext
{
    private readonly DebugInfo _info;
    private readonly FunctionInfo? _function;
    private readonly int _line;
    private readonly FrameContext _frame;

    public IMemoryReader Memory { get; }

    public ScopeContext(DebugInfo info, IMemoryReader memory, FunctionInfo? function, int line, FrameContext? frame = null)
    {
        _info = info;
        Memory = memory;
        _function = function;
        _line = line;
        _frame = frame ?? new FrameContext(memory);
    }

    /// <summary>For a frame from <see cref="CallStack"/>.</summary>
    public ScopeContext(DebugInfo info, IMemoryReader memory, StackFrame frame)
        : this(info, memory, frame.Function, frame.Line?.Line ?? frame.Function?.Line ?? 0, frame.Context)
    {
    }

    public CValue? Lookup(string name)
    {
        var variable = _info.Lookup(name, _function, _line);
        if (variable is not null)
            return ValueOf(variable, _frame);

        if (_info.Types.TryGetEnumConstant(name, out var type, out var value))
            return CValue.Integer(type, value);

        return null;
    }

    public CType? NamedType(string name) => _info.Types.Named(name);

    /// <summary>A variable's value in a frame. Throws for a parameter that was passed in registers.</summary>
    public static CValue ValueOf(VariableInfo variable, FrameContext frame) =>
        variable.Location.Resolve(frame) is int address
            ? CValue.At(variable.Type, address)
            : throw new EvaluationException($"'{variable.Name}' was passed in registers and isn't kept in memory.");
}
