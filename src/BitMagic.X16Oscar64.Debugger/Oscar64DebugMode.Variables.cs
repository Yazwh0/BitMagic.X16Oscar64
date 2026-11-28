using System.Globalization;
using BitMagic.X16Oscar64.Expressions;
using BitMagic.X16Oscar64.Types;
using BitMagic.X16Oscar64.Values;
using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol;
using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using CFrame = BitMagic.X16Oscar64.StackFrame;
using DapFrame = Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages.StackFrame;

namespace BitMagic.X16Oscar64.Debugger;

// The call stack, scopes, variables, watches and hovers. References (frame and variable ids) last until
// the program next runs.
public sealed partial class Oscar64DebugMode
{
    private readonly object _referencesLock = new();
    private readonly Dictionary<int, CFrame> _frames = new();
    private readonly Dictionary<int, VariableList> _lists = new();

    /// <summary>The rows behind a variables reference, worked out when they're asked for.</summary>
    private sealed class VariableList(ScopeContext scope, Func<VariablesArguments, IEnumerable<Row>> rows)
    {
        public ScopeContext Scope { get; } = scope;
        public Func<VariablesArguments, IEnumerable<Row>> Rows { get; } = rows;
        /// <summary>The values shown, by name, for SetVariable.</summary>
        public Dictionary<string, CValue> Shown { get; } = new();
    }

    /// <summary>One row: a value, or a reason there isn't one.</summary>
    private sealed record Row(string Name, CValue? Value, string? EvaluateName, string? Unavailable = null, string? Type = null);

    private void ClearReferences()
    {
        lock (_referencesLock)
        {
            _frames.Clear();
            _lists.Clear();
        }
    }

    private int AddList(VariableList list)
    {
        var id = _host.NewId();
        _lists[id] = list;
        return id;
    }

    #region Stack

    /// <summary>The call stack from where the CPU is, or from the BRK the program stopped on.</summary>
    private IReadOnlyList<CFrame> WalkStack() =>
        _brk is { } brk ? CallStack.Walk(_info, _memory, brk.Address, brk.CpuSp) : CallStack.Walk(_info, _memory, _emulator.Pc, CpuSp);

    public StackTraceResponse? StackTrace(StackTraceArguments arguments)
    {
        if (!_programRunning)
            return null;

        var frames = WalkStack();
        if (!frames.Any(f => f.IsSource))
            return null; // nothing of the program's: X16D's own CPU stack

        lock (_referencesLock)
        {
            var response = new StackTraceResponse();
            foreach (var frame in frames)
            {
                var id = _host.NewId();
                _frames[id] = frame;
                response.StackFrames.Add(MakeFrame(id, frame));
            }

            var start = arguments.StartFrame ?? 0;
            var levels = arguments.Levels is > 0 ? arguments.Levels.Value : int.MaxValue;
            response.TotalFrames = response.StackFrames.Count;
            var page = response.StackFrames.Skip(start).Take(levels).ToList();
            response.StackFrames.Clear();
            response.StackFrames.AddRange(page);
            return response;
        }
    }

    private DapFrame MakeFrame(int id, CFrame frame)
    {
        var reference = $"0x{frame.Pc:X6}";
        if (frame.IsSource)
        {
            var line = frame.Line!;
            return new DapFrame(id, frame.Function!.Name, line.Line, 1)
            {
                Source = SourceFor(line.Source),
                InstructionPointerReference = reference,
            };
        }

        // assembler, the runtime or the ROM: no source, but the disassembly works
        string name;
        if (frame.Function is { } f)
            name = $"{f.Name}{(f.IsBytecode ? " (bytecode)" : "")} +${frame.Pc - f.Start:X}";
        else if (_info.MemoryObjectAt(frame.Pc) is { } o)
            name = $"{o.Name} +${frame.Pc - o.Start:X}";
        else
            name = $"${frame.Pc:X4}";

        return new DapFrame(id, name, 0, 0)
        {
            InstructionPointerReference = reference,
            PresentationHint = DapFrame.PresentationHintValue.Subtle,
        };
    }

    /// <summary>A frame by id, or the top frame if the id isn't one of ours (eg no frame given).</summary>
    private CFrame? Frame(int? frameId)
    {
        lock (_referencesLock)
        {
            if (frameId is int id && _frames.TryGetValue(id, out var frame))
                return frame;
        }
        return frameId is null ? WalkStack().FirstOrDefault() : null;
    }

    #endregion

    #region Scopes and variables

    public ScopesResponse? Scopes(ScopesArguments arguments)
    {
        CFrame? frame;
        lock (_referencesLock)
        {
            if (!_frames.TryGetValue(arguments.FrameId, out frame))
                return null;
        }

        var scope = new ScopeContext(_info, _memory, frame);
        var response = new ScopesResponse();

        lock (_referencesLock)
        {
            if (frame.Function is { IsBytecode: false } function)
            {
                var line = frame.Line?.Line ?? function.Line;
                response.Scopes.Add(new Scope("Locals", AddList(new VariableList(scope, _ => Locals(function, line, frame))), false)
                {
                    PresentationHint = Scope.PresentationHintValue.Locals,
                });

                if (function.Statics.Count > 0)
                    response.Scopes.Add(new Scope("Statics", AddList(new VariableList(scope, _ => Variables(function.Statics, frame))), false));
            }

            var globals = _info.Globals.Where(g => g.Kind == VariableKind.Global && g.Source is not null && IsUserSource(g.Source)).OrderBy(g => g.Name, StringComparer.Ordinal).ToList();
            response.Scopes.Add(new Scope("Globals", AddList(new VariableList(scope, _ => Variables(globals, frame))), false));

            response.Scopes.Add(new Scope("CPU", AddList(new VariableList(scope, _ => Registers(frame))), true)
            {
                PresentationHint = Scope.PresentationHintValue.Registers,
            });
        }

        return response;
    }

    private IEnumerable<Row> Locals(FunctionInfo function, int line, CFrame frame) =>
        Variables(function.VariablesInScope(line), frame);

    private static IEnumerable<Row> Variables(IEnumerable<VariableInfo> variables, CFrame frame)
    {
        foreach (var v in variables)
        {
            if (v.Location.Resolve(frame.Context) is int address)
                yield return new Row(v.Name, CValue.At(v.Type, address), v.Name);
            else
                yield return new Row(v.Name, null, v.Name, "not available: passed in registers", v.Type.DisplayName);
        }
    }

    private IEnumerable<Row> Registers(CFrame frame)
    {
        static Row Hex(string name, int value, int digits) =>
            new(name, null, null, $"${value.ToString("X" + digits, CultureInfo.InvariantCulture)}");

        var top = frame.Pc == _emulator.Pc;
        yield return Hex("PC", frame.Pc, 4);
        if (top)
        {
            yield return Hex("A", _emulator.A, 2);
            yield return Hex("X", _emulator.X, 2);
            yield return Hex("Y", _emulator.Y, 2);
        }
        yield return Hex("SP", frame.CpuStackPointer, 2);
        yield return Hex("Stack pointer ($43)", frame.Context.StackPointer, 4);
        yield return Hex("Frame pointer ($45)", frame.Context.FramePointer, 4);
        if (top)
            yield return Hex("RAM bank", _emulator.Memory[0], 2);
    }

    public VariablesResponse? Variables(VariablesArguments arguments)
    {
        lock (_referencesLock)
        {
            if (!_lists.TryGetValue(arguments.VariablesReference, out var list))
                return null;

            var hex = arguments.Format?.Hex == true;
            var response = new VariablesResponse();
            foreach (var row in list.Rows(arguments))
                response.Variables.Add(MakeVariable(row, list, hex));
            return response;
        }
    }

    private Variable MakeVariable(Row row, VariableList list, bool hex)
    {
        if (row.Value is not { } value)
            return new Variable(row.Name, row.Unavailable ?? "", 0) { Type = row.Type, EvaluateName = row.EvaluateName };

        list.Shown[row.Name] = value;

        string display;
        try
        {
            display = ValueFormatter.Format(value, _memory, hex);
        }
        catch (Exception e)
        {
            display = $"<{e.Message}>";
        }

        var variable = new Variable(row.Name, display, 0)
        {
            Type = value.Type.DisplayName,
            EvaluateName = row.EvaluateName,
            MemoryReference = value.Address is int a ? $"0x{a:X4}" : null,
        };

        if (ValueFormatter.HasChildren(value))
        {
            variable.VariablesReference = AddList(new VariableList(list.Scope, args => Children(value, row.EvaluateName, args)));
            if (value.Type.Kind == TypeKind.Array)
                variable.IndexedVariables = value.Type.Length;
            else
                variable.NamedVariables = ValueFormatter.ChildCount(value);
        }

        return variable;
    }

    private IEnumerable<Row> Children(CValue value, string? evaluateName, VariablesArguments arguments)
    {
        var start = arguments.Start ?? 0;
        var count = arguments.Count is > 0 ? arguments.Count.Value : int.MaxValue;
        var parent = evaluateName is null ? null : Wrap(evaluateName);

        foreach (var child in ValueFormatter.Children(value, _memory, start, count))
        {
            string? childName = parent is null ? null : value.Type.Kind switch
            {
                TypeKind.Struct => $"{parent}.{child.Name}",
                TypeKind.Array => $"{parent}{child.Name}",
                _ when child.Name == "*" => $"*{parent}",
                _ => $"{parent}->{child.Name}",
            };
            yield return new Row(child.Name, child.Value, childName);
        }
    }

    /// <summary>An expression in brackets, unless it's a simple name or member path that doesn't need them.</summary>
    private static string Wrap(string expression) =>
        expression.All(c => char.IsLetterOrDigit(c) || c is '_' or '.' or '[' or ']') ? expression : $"({expression})";

    public SetVariableResponse? SetVariable(SetVariableArguments arguments)
    {
        VariableList? list;
        CValue? target;
        lock (_referencesLock)
        {
            if (!_lists.TryGetValue(arguments.VariablesReference, out list))
                return null;

            // shown already, or (if the client didn't ask for the list first) worked out now
            if (!list.Shown.TryGetValue(arguments.Name, out target))
                target = list.Rows(new VariablesArguments { VariablesReference = arguments.VariablesReference }).FirstOrDefault(r => r.Name == arguments.Name)?.Value;
        }

        if (target is null)
            throw new ProtocolException($"'{arguments.Name}' can't be changed.");

        try
        {
            Evaluator.Assign(target, Evaluator.Evaluate(arguments.Value, list.Scope), _memory);
        }
        catch (EvaluationException e)
        {
            throw new ProtocolException(e.Message);
        }

        return new SetVariableResponse { Value = ValueFormatter.Format(target, _memory, arguments.Format?.Hex == true) };
    }

    #endregion

    #region Evaluate

    public EvaluateResponse? Evaluate(EvaluateArguments arguments)
    {
        if (!_programRunning)
            return null;

        var text = arguments.Expression?.Trim() ?? "";
        if (text.Length == 0)
            return null;

        // in assembler or bytecode there are no locals, but the globals are still there
        var frame = Frame(arguments.FrameId);
        if (frame is null)
            return null;

        var scope = new ScopeContext(_info, _memory, frame);
        try
        {
            var value = Evaluator.Evaluate(text, scope);
            lock (_referencesLock)
            {
                var list = new VariableList(scope, _ => []);
                var variable = MakeVariable(new Row(text, value, text), list, arguments.Format?.Hex == true);
                return new EvaluateResponse(variable.Value, variable.VariablesReference)
                {
                    Type = variable.Type,
                    IndexedVariables = variable.IndexedVariables,
                    NamedVariables = variable.NamedVariables,
                    MemoryReference = variable.MemoryReference,
                };
            }
        }
        catch (EvaluationException) when (arguments.Context is EvaluateArguments.ContextValue.Hover or EvaluateArguments.ContextValue.Repl)
        {
            return null; // not C (or not here): let X16D try
        }
        catch (EvaluationException e)
        {
            throw new ProtocolException(e.Message);
        }
    }

    #endregion
}
