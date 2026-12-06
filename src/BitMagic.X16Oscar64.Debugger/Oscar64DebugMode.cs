using System.Text.RegularExpressions;
using BitMagic.X16Debugger.Modes;
using BitMagic.X16Emulator;
using BitMagic.X16Oscar64.Expressions;
using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Settings;
using BitMagic.X16Oscar64.Values;
using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;
using DapSource = Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages.Source;

namespace BitMagic.X16Oscar64.Debugger;

/// <summary>
/// Debugs C compiled by Oscar64 (native code, with <c>-g</c>) at the level of the source. Everything is
/// driven by system breakpoints at the starts of line ranges, set only where needed:
/// <list type="bullet">
/// <item>the user's breakpoints;</item>
/// <item>while stepping into or over, every line start (into) or the current function's (over), plus
/// the return address; stepping out, just the return address;</item>
/// <item><c>main</c>'s first line, to know the program has started (and stop on entry);</item>
/// <item>BASIC's READY, to load and RUN the program, and to know when it has finished.</item>
/// </list>
/// Between them the program runs at full speed.
/// </summary>
public sealed partial class Oscar64DebugMode : IX16DebugMode
{
    public string Name => "Oscar64";
    public int ApiVersion => DebugModeApi.Version;

    private IX16DebugHost _host = null!;
    private Emulator _emulator = null!;
    private EmulatorMemory _memory = null!;
    private OscarSettings _settings = new();
    private DebugInfo _info = null!;
    private BasicLauncher? _launcher;
    private byte[] _prg = [];
    private string? _libraryFolder;     // Oscar64's include folder, where crt.c is
    private int _mainEntry = -1;
    private int _mainReturn = -1;       // where main returns to, once it has started
    private int _brkHandler = -1;       // where the KERNAL goes on a BRK
    private volatile BrkStop? _brk;     // stopped on a BRK in the program: where it was

    /// <param name="Address">the BRK instruction</param>
    /// <param name="CpuSp">the CPU stack pointer before it</param>
    private sealed record BrkStop(int Address, int CpuSp);
    private int[] _allLineStarts = [];

    private bool _loaded;
    private volatile bool _programRunning;
    private bool _stopOnEntry;

    // set on the protocol thread, read on the emulator thread
    private volatile IReadOnlyDictionary<int, LineBreakpoint> _breakpoints = new Dictionary<int, LineBreakpoint>();
    private readonly Dictionary<string, List<LineBreakpoint>> _breakpointsBySource = new(StringComparer.OrdinalIgnoreCase);
    private volatile StepState? _step;

    // where the last stop was, to tell a line carrying on in another range from a new visit to it
    private StopPoint? _lastStop;

    private readonly object _systemLock = new();
    private readonly HashSet<int> _systemBreakpoints = new();

    /// <param name="From">where the step started</param>
    /// <param name="ReturnAddress">where the current function returns to, or -1</param>
    /// <param name="Addresses">the system breakpoints it needs</param>
    /// <param name="Assembler">where JSRs from the line go into the program's own assembler, stopped at stepping into</param>
    private sealed record StepState(DebugModeStep Kind, StopPoint From, int ReturnAddress, IReadOnlySet<int> Addresses, IReadOnlySet<int> Assembler);
    private sealed record StopPoint(int Pc, FunctionInfo? Function, int Line, int CpuSp, int SoftSp);

    private sealed class LineBreakpoint(Breakpoint breakpoint, SourceBreakpoint requested, string source, int line, IReadOnlyList<int> addresses)
    {
        public Breakpoint Breakpoint { get; } = breakpoint;
        public SourceBreakpoint Requested { get; } = requested;
        public string Source { get; } = source;
        public int Line { get; } = line;
        public IReadOnlyList<int> Addresses { get; } = addresses;
        public int Hits { get; set; }
    }

    #region Launch

    public void Launch(IX16DebugHost host, JObject? settings)
    {
        _host = host;
        _emulator = host.Emulator;
        _memory = new EmulatorMemory(_emulator);
        _settings = settings?.ToObject<OscarSettings>() ?? new OscarSettings();
        _stopOnEntry = _settings.StopOnEntry;

        var program = _settings.ProgramFile()
            ?? throw new Exception("No program given: set 'source' to the C file, or 'program' to the .prg Oscar64 built (with -g).");

        var prgPath = Path.GetFullPath(program, host.BasePath);
        if (!File.Exists(prgPath))
            throw new Exception($"Program '{prgPath}' not found.");
        var dbjPath = string.IsNullOrWhiteSpace(_settings.Dbj) ? Path.ChangeExtension(prgPath, ".dbj") : Path.GetFullPath(_settings.Dbj, host.BasePath);
        if (!File.Exists(dbjPath))
            throw new Exception($"No debug information '{dbjPath}': build with Oscar64's -g option.");

        _prg = File.ReadAllBytes(prgPath);
        _info = DebugInfo.Load(dbjPath, prgPath);

        var startup = _info.MemoryMap.FirstOrDefault(m => m.Name == "startup");
        _libraryFolder = startup is null ? null : DebugInfo.Normalise(Path.GetDirectoryName(startup.Source) ?? "");

        // main's first line tells us the program has started; in a -bc build main is bytecode, and then
        // only RUNning it (or one of our breakpoints) does
        var main = _info.Functions.FirstOrDefault(f => f.Name == "main")
            ?? throw new Exception("There's no main in the debug information.");
        _mainEntry = main.IsBytecode ? -1 : main.FirstLineAddress;
        if (main.IsBytecode && _stopOnEntry)
        {
            host.Logger.LogError("Can't stop on entry: main is bytecode.");
            _stopOnEntry = false;
        }

        _allLineStarts = _info.Functions.Where(f => !f.IsBytecode).SelectMany(f => f.Lines).Select(l => l.Start).Distinct().ToArray();

        host.Logger.LogLine($"Oscar64: '{Path.GetFileName(prgPath)}', {_info.Functions.Count(f => !f.IsBytecode && IsUserSource(f.Source))} functions of yours with line information.");
        WarnAboutBytecode();

        if (_settings.Run)
            _launcher = BasicLauncher.Find(_emulator);

        SyncSystemBreakpoints();
    }

    /// <summary>Whether a source is the program's own rather than Oscar64's library.</summary>
    private bool IsUserSource(string source) =>
        _libraryFolder is null || !DebugInfo.Normalise(source).StartsWith(_libraryFolder + "/", StringComparison.OrdinalIgnoreCase);

    private void WarnAboutBytecode()
    {
        var bytecode = _info.Functions.Where(f => f.IsBytecode && IsUserSource(f.Source)).Select(f => f.Name).ToList();
        if (bytecode.Count == 0)
            return;

        var names = string.Join(", ", bytecode.Take(10)) + (bytecode.Count > 10 ? $" and {bytecode.Count - 10} more" : "");
        _host.Logger.LogError($"These functions are bytecode, which can't be debugged: {names}. They run, but breakpoints in them won't be hit and stepping goes past them. Build with -n (the default) rather than -bc, or mark them __native.");
    }

    #endregion

    #region System breakpoints

    /// <summary>Sets the system breakpoints that should be set now, and clears the rest.</summary>
    private void SyncSystemBreakpoints()
    {
        lock (_systemLock)
        {
            var wanted = new HashSet<int>(_breakpoints.Keys);
            if (_launcher is not null && !_loaded)
                wanted.Add(_launcher.NmainDebuggerAddress);
            if (_mainEntry >= 0 && (!_programRunning || _stopOnEntry))
                wanted.Add(_mainEntry);
            if (_mainReturn >= 0 && _programRunning)
                wanted.Add(_mainReturn);
            if (_brkHandler >= 0 && _programRunning)
                wanted.Add(_brkHandler);
            if (_step is { } step)
                wanted.UnionWith(step.Addresses);

            foreach (var address in _systemBreakpoints.Except(wanted).ToList())
            {
                _host.SetSystemBreakpoint(address, false);
                _systemBreakpoints.Remove(address);
            }
            foreach (var address in wanted.Except(_systemBreakpoints).ToList())
            {
                _host.SetSystemBreakpoint(address);
                _systemBreakpoints.Add(address);
            }
        }
    }

    public DebugModeStop OnSystemBreakpoint(int debuggerAddress)
    {
        var stop = SystemBreakpoint(debuggerAddress);
        if (stop.Stop)
        {
            _step = null;
            _lastStop = CurrentStopPoint();
            SyncSystemBreakpoints();
            if (_settings.RenderOnStop)
                RenderScreen();
        }
        return stop;
    }

    private DebugModeStop SystemBreakpoint(int debuggerAddress)
    {
        if (_launcher is not null && debuggerAddress == _launcher.NmainDebuggerAddress)
            return OnReady();

        if (debuggerAddress == _brkHandler && _programRunning)
            return OnBrk();

        var pc = debuggerAddress & 0xffff;
        if (debuggerAddress > 0xffff)
            return DebugModeStop.Continue; // not ours: all our code is below $A000

        if (pc == _mainEntry && !_programRunning)
        {
            _programRunning = true;

            // main returns into crt.c's startup: that's the end of the program
            var frames = CallStack.Walk(_info, _memory, pc, CpuSp, maxFrames: 2);
            _mainReturn = frames.Count > 1 ? frames[1].Pc + 3 : -1;

            // the KERNAL's BRK handler goes through this RAM vector (CBINV), set up by now; it's in bank 0 if in ROM
            _brkHandler = _memory.ReadWord(0x0316);
            SyncSystemBreakpoints();

            if (_stopOnEntry)
            {
                _stopOnEntry = false;
                return new DebugModeStop(true, StoppedEvent.ReasonValue.Entry, "Entry");
            }
        }

        if (pc == _mainReturn && _programRunning)
            return ProgramEnded(); // the startup code has no lines, so no breakpoint of ours is here too

        if (!_programRunning && (_breakpoints.ContainsKey(pc) || _step is not null))
            _programRunning = true; // started some other way (run: false, or a bytecode main)

        var step = _step;
        if (step is not null && StepEnds(step, pc))
            return DebugModeStop.Step();

        if (_breakpoints.TryGetValue(pc, out var breakpoint))
            return BreakpointHit(breakpoint, pc);

        return DebugModeStop.Continue;
    }

    /// <summary>BASIC is at READY after booting: load the program and RUN it.</summary>
    private DebugModeStop OnReady()
    {
        if (_loaded)
            return DebugModeStop.Continue;

        _loaded = true;
        BasicLauncher.Load(_memory, _prg);
        _launcher!.Run(_memory);
        if (_mainEntry < 0)
            _programRunning = true; // a bytecode main: nothing to tell us when it starts
        SyncSystemBreakpoints();     // READY isn't needed any more
        return DebugModeStop.Continue;
    }

    /// <summary>
    /// The KERNAL's BRK handler: if the BRK was in the program, stop as an exception at its line. The
    /// KERNAL's IRQ entry has pushed A, X, Y and more on top of what the BRK pushed (P, then the return
    /// address, which is the BRK plus 2), so look for that: a P with the B flag, then an address just
    /// after a BRK in the program's code.
    /// </summary>
    private DebugModeStop OnBrk()
    {
        var sp = CpuSp;
        for (var s = sp + 1; s <= Math.Min(sp + 16, 0xfd); s++)
        {
            var p = _memory.ReadByte(0x100 + s);
            var brk = _memory.ReadWord(0x100 + s + 1) - 2;
            if ((p & 0x10) == 0 || brk < 0 || _memory.ReadByte(brk) != 0x00)
                continue;
            if (_info.FunctionAt(brk) is null && _info.MemoryObjectAt(brk) is not { Type: "NATIVE_CODE" })
                continue;

            _brk = new BrkStop(brk, s + 2);
            var line = _info.LineAt(brk);
            var where = line is null ? $"${brk:X4}" : $"{line.Function.Name}, line {line.Line}";
            return DebugModeStop.Exception($"BRK in {where}");
        }
        return DebugModeStop.Continue; // not the program's: let the KERNAL have it (the monitor)
    }

    /// <summary>main has returned.</summary>
    private DebugModeStop ProgramEnded()
    {
        _programRunning = false;
        _step = null;
        SyncSystemBreakpoints();

        if (_settings.TerminateAtEnd)
            return DebugModeStop.End("The program has finished.");

        _host.Logger.LogLine("The program has finished.");
        return DebugModeStop.Continue;
    }

    private int CpuSp => _emulator.StackPointer & 0xff;

    private StopPoint CurrentStopPoint()
    {
        var pc = _emulator.Pc;
        return new StopPoint(pc, _info.FunctionAt(pc), _info.LineAt(pc)?.Line ?? 0, CpuSp, _memory.ReadWord(Code.ZeroPage.Stack));
    }

    /// <summary>
    /// Whether arriving at a line start is the same visit to the line as <paramref name="from"/>: the
    /// same line in the same frame, further on. Oscar64 splits lines into ranges that run one after
    /// another (even at -O0), and that shouldn't count as a new line.
    /// </summary>
    private bool SameVisit(StopPoint? from, int pc, LineRange line) =>
        from is not null && from.Function == line.Function && from.Line == line.Line &&
        from.CpuSp == CpuSp && from.SoftSp == _memory.ReadWord(Code.ZeroPage.Stack) && pc > from.Pc;

    private bool StepEnds(StepState step, int pc)
    {
        var sp = CpuSp;

        if (step.Assembler.Contains(pc))
            return true;

        if (pc == step.ReturnAddress)
            return sp > step.From.CpuSp; // back in the caller (and not a recursive call returning to the same place)

        if (step.Kind == DebugModeStep.Out)
            return false;

        var line = _info.LineStartingAt(pc);
        if (line is null)
            return false;

        if (step.Kind == DebugModeStep.Over && sp < step.From.CpuSp)
            return false; // in something it called

        return !SameVisit(step.From, pc, line);
    }

    private DebugModeStop BreakpointHit(LineBreakpoint breakpoint, int pc)
    {
        var line = _info.LineStartingAt(pc);
        if (line is not null && SameVisit(_lastStop, pc, line))
            return DebugModeStop.Continue;

        var requested = breakpoint.Requested;
        if (!string.IsNullOrWhiteSpace(requested.Condition))
        {
            try
            {
                if (!Evaluator.Evaluate(requested.Condition, TopScope()).IsTrue(_memory))
                    return DebugModeStop.Continue;
            }
            catch (EvaluationException e)
            {
                return DebugModeStop.Exception($"Breakpoint condition '{requested.Condition}' on line {breakpoint.Line} failed: {e.Message}");
            }
        }

        breakpoint.Hits++;
        if (!string.IsNullOrWhiteSpace(requested.HitCondition) && !HitConditionMet(requested.HitCondition, breakpoint.Hits))
            return DebugModeStop.Continue;

        if (!string.IsNullOrWhiteSpace(requested.LogMessage))
        {
            _host.SendEvent(new OutputEvent(Interpolate(requested.LogMessage) + Environment.NewLine) { Category = OutputEvent.CategoryValue.Console });
            return DebugModeStop.Continue;
        }

        return DebugModeStop.Breakpoint($"Breakpoint on line {breakpoint.Line}", breakpoint.Breakpoint.Id is int id ? [id] : null);
    }

    private static bool HitConditionMet(string condition, int hits)
    {
        condition = condition.Trim();
        var op = condition.StartsWith(">=") ? ">=" : condition.StartsWith('>') ? ">" : condition.StartsWith('%') ? "%" : condition.StartsWith("==") ? "==" : condition.StartsWith('=') ? "=" : "";
        if (!int.TryParse(condition[op.Length..].Trim(), out var n))
            return true;

        return op switch
        {
            ">=" => hits >= n,
            ">" => hits > n,
            "%" => n > 0 && hits % n == 0,
            _ => hits == n,
        };
    }

    /// <summary>A log point's message, with <c>{expression}</c> replaced by its value.</summary>
    private string Interpolate(string message) =>
        LogExpression().Replace(message, m =>
        {
            try
            {
                return ValueFormatter.Format(Evaluator.Evaluate(m.Groups[1].Value, TopScope()), _memory);
            }
            catch (EvaluationException e)
            {
                return $"<{e.Message}>";
            }
        });

    [GeneratedRegex(@"\{([^}]+)\}")]
    private static partial Regex LogExpression();

    /// <summary>Names as seen where the CPU is now.</summary>
    private ScopeContext TopScope()
    {
        var pc = _emulator.Pc;
        return new ScopeContext(_info, _memory, _info.FunctionAt(pc), _info.LineAt(pc)?.Line ?? 0);
    }

    private byte[]? _frame;

    /// <summary>
    /// Draws the whole screen from VERA as it is now and leaves it in the display, so the window shows it.
    /// Only the display is run, on a copy of the state, so the emulation itself is unchanged.
    /// </summary>
    private void RenderScreen()
    {
        if (_emulator.Headless)
            return;

        _frame ??= new byte[_emulator.DisplayRaw.Length];
        _emulator.RenderAhead(_emulator.RenderAheadCycles(Emulator.DisplayRenderMode.FromState), () => _emulator.DisplayRaw.CopyTo(_frame));
        _frame.CopyTo(_emulator.DisplayRaw);
        _emulator.RenderReady = true;
    }

    #endregion

    #region Execution control

    public bool Step(DebugModeStep step)
    {
        ClearReferences();

        // after a BRK the CPU is in the KERNAL's handler: X16D steps it from there
        if (_brk is not null)
        {
            _brk = null;
            return false;
        }

        if (step == DebugModeStep.Pause)
            return false; // pause the CPU wherever it is

        var pc = _emulator.Pc;
        var function = _info.FunctionAt(pc);
        var line = _info.LineAt(pc);
        if (function is null || function.IsBytecode || line is null)
            return false; // not on a C line (assembler, the runtime, the ROM): X16D steps the CPU

        var frames = CallStack.Walk(_info, _memory, pc, CpuSp, maxFrames: 2);
        var returnAddress = frames.Count > 1 ? frames[1].Pc + 3 : -1;

        var addresses = step switch
        {
            DebugModeStep.Into => _allLineStarts.ToHashSet(),
            DebugModeStep.Over => function.Lines.Select(l => l.Start).ToHashSet(),
            _ => new HashSet<int>(),
        };
        if (returnAddress >= 0)
            addresses.Add(returnAddress);

        var assembler = step == DebugModeStep.Into ? AssemblerCalls(function, line.Line) : new HashSet<int>();
        addresses.UnionWith(assembler);

        _step = new StepState(step, CurrentStopPoint(), returnAddress, addresses, assembler);
        SyncSystemBreakpoints();
        return true;
    }

    /// <summary>
    /// Where the line's JSRs go into the program's own code that has no lines (assembler), so stepping
    /// into one stops on its first instruction and X16D's 6502 stepping takes over, as BASIC's SYS does.
    /// Calls into Oscar64's runtime (multiplication and so on) and the ROM aren't stopped in.
    /// </summary>
    private HashSet<int> AssemblerCalls(FunctionInfo function, int line)
    {
        var targets = new HashSet<int>();
        foreach (var range in function.Lines.Where(l => l.Line == line))
        {
            foreach (var i in Code.Instruction.Walk(_memory, range.Start, range.End))
            {
                if (i.Opcode != Code.Instruction.Jsr || i.Operand >= 0xa000)
                    continue;
                if (_info.FunctionAt(i.Operand) is { IsBytecode: false })
                    continue; // C: stepped into at its first line anyway
                var target = _info.MemoryObjectAt(i.Operand);
                if (target is not null && target.Type == "NATIVE_CODE" && IsUserSource(target.Source))
                    targets.Add(i.Operand);
            }
        }
        return targets;
    }

    public void Continue()
    {
        _brk = null;
        _step = null;
        SyncSystemBreakpoints();
        ClearReferences();
    }

    #endregion

    #region Breakpoints

    private static bool IsCSource(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".c" or ".h" or ".cpp" or ".hpp" or ".cc";

    public SetBreakpointsResponse? SetBreakpoints(SetBreakpointsArguments arguments)
    {
        var path = arguments.Source?.Path;
        if (path is null)
            return null;

        var source = _info.ResolveSource(path);
        if (source is null && !IsCSource(path))
            return null; // not C: X16D's

        var response = new SetBreakpointsResponse();
        var requested = arguments.Breakpoints ?? [];
        var created = new List<LineBreakpoint>();

        if (source is null)
        {
            foreach (var b in requested)
                response.Breakpoints.Add(new Breakpoint { Verified = false, Line = b.Line, Message = "This file isn't part of the program being debugged." });
        }
        else
        {
            var lines = _info.LinesWithCode(source).ToList();
            var functions = _info.Functions.Where(f => DebugInfo.SamePath(f.Source, source)).OrderBy(f => f.Line).ToList();
            foreach (var b in requested)
            {
                // bytecode functions have no lines, so go by the function the line is in: the last one declared before it
                if (functions.LastOrDefault(f => f.Line <= b.Line) is { IsBytecode: true })
                {
                    response.Breakpoints.Add(new Breakpoint { Verified = false, Line = b.Line, Message = "This is bytecode, which can't be debugged: build with -n or mark the function __native." });
                    continue;
                }

                // the first line with code from here on
                var line = lines.FirstOrDefault(l => l >= b.Line);
                IReadOnlyList<LineRange> ranges = line == 0 ? [] : _info.RangesForLine(source, line);
                if (ranges.Count == 0)
                {
                    response.Breakpoints.Add(new Breakpoint { Verified = false, Line = b.Line, Message = "There's no code here or after it." });
                    continue;
                }

                var existing = created.FirstOrDefault(c => c.Line == line);
                if (existing is not null)
                {
                    response.Breakpoints.Add(existing.Breakpoint);
                    continue;
                }

                var breakpoint = new Breakpoint { Id = _host.NewId(), Verified = true, Line = line, Source = SourceFor(source) };
                created.Add(new LineBreakpoint(breakpoint, b, source, line, ranges.Select(r => r.Start).ToList()));
                response.Breakpoints.Add(breakpoint);
            }
        }

        lock (_breakpointsBySource)
        {
            _breakpointsBySource[DebugInfo.Normalise(source ?? path)] = created;

            var merged = new Dictionary<int, LineBreakpoint>();
            foreach (var b in _breakpointsBySource.Values.SelectMany(l => l))
                foreach (var address in b.Addresses)
                    merged.TryAdd(address, b);
            _breakpoints = merged;
        }

        SyncSystemBreakpoints();
        return response;
    }

    #endregion

    #region Sources

    /// <summary>The source file on this machine for a path in the .dbj.</summary>
    private string LocalPath(string dbjPath)
    {
        var path = dbjPath.Replace('/', Path.DirectorySeparatorChar);
        if (File.Exists(path) || string.IsNullOrWhiteSpace(_settings.SourceFolder))
            return path;

        var candidate = Path.Combine(Path.GetFullPath(_settings.SourceFolder, _host.BasePath), Path.GetFileName(path));
        return File.Exists(candidate) ? candidate : path;
    }

    private DapSource SourceFor(string dbjPath)
    {
        var path = LocalPath(dbjPath);
        return new DapSource
        {
            Name = Path.GetFileName(path),
            Path = path,
            PresentationHint = IsUserSource(dbjPath) ? DapSource.PresentationHintValue.Normal : DapSource.PresentationHintValue.Deemphasize,
        };
    }

    public SourceResponse? Source(SourceArguments arguments) => null;

    #endregion
}
