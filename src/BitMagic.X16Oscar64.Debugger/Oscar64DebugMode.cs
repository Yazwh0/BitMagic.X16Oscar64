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
///
/// There can be several programs (eg a menu and the game it loads), and X16D says when the kernal loads a file
/// (<see cref="IX16DebugModeLoads"/>): the one loaded is the one debugged, and only its breakpoints are set.
/// </summary>
public sealed partial class Oscar64DebugMode : IX16DebugMode, IX16DebugModeLoads
{
    public string Name => "Oscar64";
    public int ApiVersion => DebugModeApi.Version;

    private IX16DebugHost _host = null!;
    private Emulator _emulator = null!;
    private EmulatorMemory _memory = null!;
    private OscarSettings _settings = new();
    private IReadOnlyList<DebuggedProgram> _programs = [];
    private volatile DebuggedProgram? _active;  // the program in memory, if it's one of ours
    private BasicLauncher? _launcher;
    private int _mainReturn = -1;       // where main returns to, once it has started
    private int _brkHandler = -1;       // where the KERNAL goes on a BRK
    private volatile BrkStop? _brk;     // stopped on a BRK in the program: where it was

    /// <param name="Address">the BRK instruction</param>
    /// <param name="CpuSp">the CPU stack pointer before it</param>
    private sealed record BrkStop(int Address, int CpuSp);

    /// <summary>The debug information in use: the loaded program's, or (with none loaded) the first's.</summary>
    private DebugInfo _info => (_active ?? _programs[0]).Info;
    private int MainEntry => _active?.MainEntry ?? -1;

    private bool _loaded;
    private volatile bool _programRunning;
    private bool _stopOnEntry;

    // the loaded program's breakpoints, by address: set on either thread, read on the emulator thread
    private volatile IReadOnlyDictionary<int, ArmedBreakpoint> _breakpoints = new Dictionary<int, ArmedBreakpoint>();
    // every breakpoint, by the path VS Code gave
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

    /// <summary>
    /// A breakpoint VS Code set, and where it is in each program that has the line. <paramref name="reason"/> is
    /// why it's in none of them.
    /// </summary>
    private sealed class LineBreakpoint(Breakpoint breakpoint, SourceBreakpoint requested, IReadOnlyDictionary<DebuggedProgram, Placement> places, string? reason)
    {
        public Breakpoint Breakpoint { get; } = breakpoint;
        public SourceBreakpoint Requested { get; } = requested;
        public IReadOnlyDictionary<DebuggedProgram, Placement> Places { get; } = places;
        public string? Reason { get; } = reason;
        public int Hits { get; set; }
    }

    /// <summary>Where a breakpoint is in one program: the line with code it moved to, and the starts of its ranges.</summary>
    private sealed record Placement(string Source, int Line, IReadOnlyList<int> Addresses);

    /// <summary>A breakpoint set in the loaded program.</summary>
    private sealed record ArmedBreakpoint(LineBreakpoint Breakpoint, Placement Place);

    #region Launch

    public void Launch(IX16DebugHost host, JObject? settings)
    {
        _host = host;
        _emulator = host.Emulator;
        _memory = new EmulatorMemory(_emulator);
        _settings = settings?.ToObject<OscarSettings>() ?? new OscarSettings();
        _stopOnEntry = _settings.StopOnEntry;

        var files = _settings.ProgramList();
        if (files.Count == 0)
            throw new Exception("No program given: set 'source' to the C file (or 'programs' for several), or 'program' to the .prg Oscar64 built (with -g).");

        _programs = files.Select(f => DebuggedProgram.Load(f, host.BasePath)).ToList();
        foreach (var program in _programs)
        {
            var functions = program.Info.Functions.Count(f => !f.IsBytecode && program.IsUserSource(f.Source));
            var onCard = _programs.Count > 1 ? $" ({program.Name} on the SD card)" : "";
            host.Logger.LogLine($"Oscar64: '{Path.GetFileName(program.PrgPath)}'{onCard}, {functions} functions of yours with line information.");
            WarnAboutBytecode(program);
        }

        if (_settings.Run)
            _launcher = BasicLauncher.Find(_emulator);

        // loaded from the start: the one that's run, or the only one. With several and nothing run, none is until
        // the kernal loads one.
        var initial = _settings.Run || _programs.Count == 1 ? _programs[0] : null;

        // main's first line tells us the program has started; in a -bc build main is bytecode, and then
        // only RUNning it (or one of our breakpoints) does
        if (initial is { MainIsBytecode: true } && _stopOnEntry)
        {
            host.Logger.LogError("Can't stop on entry: main is bytecode.");
            _stopOnEntry = false;
        }

        Activate(initial, atStart: true);
    }

    /// <summary>Whether a source is the program's own rather than Oscar64's library.</summary>
    private bool IsUserSource(string source) => (_active ?? _programs[0]).IsUserSource(source);

    private void WarnAboutBytecode(DebuggedProgram program)
    {
        var bytecode = program.Info.Functions.Where(f => f.IsBytecode && program.IsUserSource(f.Source)).Select(f => f.Name).ToList();
        if (bytecode.Count == 0)
            return;

        var names = string.Join(", ", bytecode.Take(10)) + (bytecode.Count > 10 ? $" and {bytecode.Count - 10} more" : "");
        var which = _programs.Count > 1 ? $"In '{Path.GetFileName(program.PrgPath)}', these" : "These";
        _host.Logger.LogError($"{which} functions are bytecode, which can't be debugged: {names}. They run, but breakpoints in them won't be hit and stepping goes past them. Build with -n (the default) rather than -bc, or mark them __native.");
    }

    #endregion

    #region Programs

    /// <summary>
    /// Makes a program the one loaded, or none: its breakpoints are set, and VS Code is told which breakpoints are
    /// now verified and which aren't. It starts again from not running.
    /// </summary>
    private void Activate(DebuggedProgram? program, bool atStart = false)
    {
        _active = program;
        _programRunning = !atStart && program is { MainIsBytecode: true }; // a bytecode main: nothing to tell us when it starts
        _mainReturn = -1;
        _step = null;
        _lastStop = null;
        _brk = null;
        if (!atStart)
            _stopOnEntry = _settings.StopOnEntry && program is { MainIsBytecode: false };

        ArmBreakpoints(sendEvents: !atStart);
        SyncSystemBreakpoints();
    }

    /// <summary>
    /// The kernal is loading a file. If it's one of the programs, that's the one debugged now; if it's something
    /// else going over the loaded program, nothing is debugged until one is loaded again.
    /// </summary>
    public void OnFileLoad(DebugModeFileLoad load)
    {
        var file = ReadSdCardFile(load.SdCardPath);
        var program = file is null ? null : _programs.FirstOrDefault(p =>
            p.IsThisFile(file) && load.HasHeader && load.DebuggerAddress == p.LoadAddress);

        if (program is not null)
        {
            if (_programs.Count > 1 || program != _active)
                _host.Logger.LogLine($"Oscar64: {load.SdCardPath} loaded, debugging '{Path.GetFileName(program.PrgPath)}'.");
            Activate(program);
            return;
        }

        // one of ours by name, but not the same: an old build, most likely
        if (_programs.FirstOrDefault(p => p.HasName(load.SdCardPath)) is { } stale)
            _host.Logger.LogError($"Oscar64: {load.SdCardPath} on the SD card isn't the '{Path.GetFileName(stale.PrgPath)}' being debugged, so it won't be debugged. Is it an old build?");

        if (_active is { } active && active.OverlapsLoad(load.DebuggerAddress, load.Length))
        {
            _host.Logger.LogLine($"Oscar64: {load.SdCardPath} was loaded over '{Path.GetFileName(active.PrgPath)}', so it isn't debugged now.");
            Activate(null);
        }
    }

    /// <summary>A file on the SD card, header and all, or null if it can't be read.</summary>
    private byte[]? ReadSdCardFile(string sdCardPath)
    {
        try
        {
            var fileSystem = _emulator.SdCard?.FileSystem;
            var path = sdCardPath.TrimStart('/');
            if (fileSystem is null || !fileSystem.FileExists(path))
                return null;

            // read only: a writable stream would write the directory entry back over the X16's own changes
            using var stream = fileSystem.OpenFile(path, FileMode.Open, FileAccess.Read);
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
        catch (Exception e)
        {
            _host.Logger.LogError($"Oscar64: couldn't read {sdCardPath} from the SD card: {e.Message}");
            return null;
        }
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
            if (MainEntry >= 0 && (!_programRunning || _stopOnEntry))
                wanted.Add(MainEntry);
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
        if (debuggerAddress > 0xffff || _active is null)
            return DebugModeStop.Continue; // not ours: all our code is below $A000, and there's none with nothing loaded

        if (pc == MainEntry && !_programRunning)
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

        // the first program; it's the loaded one from the start, unless something was loaded over it since
        var run = _programs[0];
        if (_active != run)
            Activate(run);

        BasicLauncher.Load(_memory, run.Prg);
        _launcher!.Run(_memory);
        if (run.MainIsBytecode)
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

    private DebugModeStop BreakpointHit(ArmedBreakpoint armed, int pc)
    {
        var line = _info.LineStartingAt(pc);
        if (line is not null && SameVisit(_lastStop, pc, line))
            return DebugModeStop.Continue;

        var breakpoint = armed.Breakpoint;
        var lineNumber = armed.Place.Line;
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
                return DebugModeStop.Exception($"Breakpoint condition '{requested.Condition}' on line {lineNumber} failed: {e.Message}");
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

        return DebugModeStop.Breakpoint($"Breakpoint on line {lineNumber}", breakpoint.Breakpoint.Id is int id ? [id] : null);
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

        if (_active is not { } program)
            return false; // none of ours loaded: X16D steps the CPU

        var pc = _emulator.Pc;
        var function = _info.FunctionAt(pc);
        var line = _info.LineAt(pc);
        if (function is null || function.IsBytecode || line is null)
            return false; // not on a C line (assembler, the runtime, the ROM): X16D steps the CPU

        var frames = CallStack.Walk(_info, _memory, pc, CpuSp, maxFrames: 2);
        var returnAddress = frames.Count > 1 ? frames[1].Pc + 3 : -1;

        var addresses = step switch
        {
            DebugModeStep.Into => program.AllLineStarts.ToHashSet(),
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

        // the file as each program has it, in the programs that have it
        var sources = _programs.Select(p => (Program: p, Source: p.Info.ResolveSource(path)))
            .Where(s => s.Source is not null).Select(s => (s.Program, Source: s.Source!)).ToList();
        if (sources.Count == 0 && !IsCSource(path))
            return null; // not C: X16D's

        var response = new SetBreakpointsResponse();
        var created = new List<LineBreakpoint>();

        foreach (var b in arguments.Breakpoints ?? [])
        {
            var places = new Dictionary<DebuggedProgram, Placement>();
            string? reason = sources.Count == 0
                ? $"This file isn't part of the program{(_programs.Count > 1 ? "s" : "")} being debugged."
                : null;

            foreach (var (program, source) in sources)
            {
                if (Place(program, source, b.Line, out var why) is { } place)
                    places[program] = place;
                else
                    reason ??= why;
            }

            // two breakpoints that moved to the same line are the one breakpoint
            var existing = places.Count == 0 ? null : created.FirstOrDefault(c => SamePlaces(c.Places, places));
            if (existing is not null)
            {
                response.Breakpoints.Add(existing.Breakpoint);
                continue;
            }

            var breakpoint = new LineBreakpoint(new Breakpoint { Id = _host.NewId(), Line = b.Line }, b, places, places.Count == 0 ? reason : null);
            created.Add(breakpoint);
            response.Breakpoints.Add(breakpoint.Breakpoint);
        }

        lock (_breakpointsBySource)
            _breakpointsBySource[DebugInfo.Normalise(path)] = created;

        ArmBreakpoints(sendEvents: false); // the response says how they are
        SyncSystemBreakpoints();
        return response;
    }

    /// <summary>
    /// Where a breakpoint goes in a program: the first line with code from <paramref name="line"/> on, or null (and
    /// why) if there isn't one.
    /// </summary>
    private static Placement? Place(DebuggedProgram program, string source, int line, out string? reason)
    {
        var info = program.Info;

        // bytecode functions have no lines, so go by the function the line is in: the last one declared before it
        var functions = info.Functions.Where(f => DebugInfo.SamePath(f.Source, source)).OrderBy(f => f.Line);
        if (functions.LastOrDefault(f => f.Line <= line) is { IsBytecode: true })
        {
            reason = "This is bytecode, which can't be debugged: build with -n or mark the function __native.";
            return null;
        }

        var withCode = info.LinesWithCode(source).FirstOrDefault(l => l >= line);
        IReadOnlyList<LineRange> ranges = withCode == 0 ? [] : info.RangesForLine(source, withCode);
        if (ranges.Count == 0)
        {
            reason = "There's no code here or after it.";
            return null;
        }

        reason = null;
        return new Placement(source, withCode, ranges.Select(r => r.Start).ToList());
    }

    private static bool SamePlaces(IReadOnlyDictionary<DebuggedProgram, Placement> a, IReadOnlyDictionary<DebuggedProgram, Placement> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var other) && other.Line == kv.Value.Line && other.Source == kv.Value.Source);

    /// <summary>
    /// Sets the loaded program's breakpoints, and makes every breakpoint say whether it's set: verified, at the
    /// line it moved to, if it's in the loaded program; otherwise not, and why. With <paramref name="sendEvents"/>,
    /// VS Code is told about those that changed.
    /// </summary>
    private void ArmBreakpoints(bool sendEvents)
    {
        var changed = new List<Breakpoint>();
        lock (_breakpointsBySource)
        {
            var active = _active;
            var armed = new Dictionary<int, ArmedBreakpoint>();
            foreach (var b in _breakpointsBySource.Values.SelectMany(l => l))
            {
                var place = active is not null && b.Places.TryGetValue(active, out var p) ? p : null;
                if (place is not null)
                    foreach (var address in place.Addresses)
                        armed.TryAdd(address, new ArmedBreakpoint(b, place));

                if (ShowAs(b, place))
                    changed.Add(b.Breakpoint);
            }
            _breakpoints = armed;
        }

        if (sendEvents)
            foreach (var breakpoint in changed)
                _host.SendEvent(new BreakpointEvent(BreakpointEvent.ReasonValue.Changed, breakpoint));
    }

    /// <summary>Updates what VS Code is told about a breakpoint. Returns whether that changed.</summary>
    private bool ShowAs(LineBreakpoint b, Placement? place)
    {
        var breakpoint = b.Breakpoint;
        bool verified;
        int line;
        DapSource? source;
        string? message;

        if (place is not null)
        {
            (verified, line, source, message) = (true, place.Line, SourceFor(place.Source), null);
        }
        else
        {
            // in programs that aren't loaded: it's set once one is
            var waiting = b.Places.Keys.Select(p => p.Name).ToList();
            message = waiting.Count > 0 ? $"Set when {string.Join(" or ", waiting)} is loaded." : b.Reason;
            (verified, line, source) = (false, b.Requested.Line, null);
        }

        var changed = breakpoint.Verified != verified || breakpoint.Line != line || breakpoint.Message != message ||
            breakpoint.Source?.Path != source?.Path;
        breakpoint.Verified = verified;
        breakpoint.Line = line;
        breakpoint.Message = message;
        breakpoint.Source = source;
        return changed;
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
