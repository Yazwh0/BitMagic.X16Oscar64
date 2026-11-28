using BitMagic.X16Oscar64.Code;
using BitMagic.X16Oscar64.Dbj;
using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Types;

namespace BitMagic.X16Oscar64;

/// <summary>
/// A program's debug information: the .dbj, made easy to query, and checked against the program's
/// code where the .dbj alone gets it wrong (parameters passed in registers, frame sizes).
/// </summary>
public sealed class DebugInfo
{
    public TypeTable Types { get; }
    /// <summary>All functions, in address order.</summary>
    public IReadOnlyList<FunctionInfo> Functions { get; }
    /// <summary>Globals, and statics in functions (which are also in each <see cref="FunctionInfo.Statics"/>).</summary>
    public IReadOnlyList<VariableInfo> Globals { get; }
    /// <summary>Objects in the memory map (code, data, bss), in address order.</summary>
    public IReadOnlyList<DbjMemory> MemoryMap { get; }

    private readonly LineRange[] _lines;

    public DebugInfo(DbjFile dbj, IMemoryReader? code = null)
    {
        Types = new TypeTable(dbj.Types);
        MemoryMap = dbj.Memory.Where(m => m.End > m.Start).OrderBy(m => m.Start).ToList();

        var functions = new List<FunctionInfo>();
        foreach (var f in dbj.Functions.Where(f => f.End > f.Start).OrderBy(f => f.Start))
        {
            var function = new FunctionInfo
            {
                Name = f.Name,
                XName = f.XName,
                Start = f.Start,
                End = f.End,
                Source = f.Source,
                Line = f.Line,
                Type = Types.Get(f.TypeId),
            };

            function.Lines = f.Lines
                .Where(l => l.End > l.Start)
                .OrderBy(l => l.Start)
                .Select(l => new LineRange(l.Start, l.End, l.Source, l.Line, function))
                .ToList();

            if (code is not null && !function.IsBytecode)
                function.Prologue = Prologue.Read(code, function.Start, function.FirstLineAddress);

            function.Parameters = f.Variables
                .Where(v => v.Enter is null)
                .Select(v => Variable(v, VariableKind.Parameter, function, code))
                .ToList();

            function.Locals = f.Variables
                .Where(v => v.Enter is not null)
                .Select(v => Variable(v, VariableKind.Local, function, code))
                .ToList();

            functions.Add(function);
        }
        Functions = functions;

        var globals = new List<VariableInfo>();
        var statics = new Dictionary<FunctionInfo, List<VariableInfo>>();
        foreach (var v in dbj.Variables)
        {
            // a static in a function is listed with the globals; it's declared inside the function's lines
            var declaration = v.References.FirstOrDefault();
            var owner = declaration is null ? null : functions.FirstOrDefault(f =>
                SamePath(f.Source, declaration.Source) && declaration.Line > f.Line && declaration.Line <= f.LastLine);

            var variable = Variable(v, owner is null ? VariableKind.Global : VariableKind.Static, owner, null);
            globals.Add(variable);
            if (owner is not null)
            {
                if (!statics.TryGetValue(owner, out var list))
                    statics[owner] = list = [];
                list.Add(variable);
            }
        }
        Globals = globals;
        foreach (var (f, list) in statics)
            f.Statics = list;

        _lines = functions.SelectMany(f => f.Lines).OrderBy(l => l.Start).ToArray();
    }

    /// <summary>Loads a .dbj, and the .prg if given (or found next to it) to check the code.</summary>
    public static DebugInfo Load(string dbjPath, string? prgPath = null)
    {
        prgPath ??= Path.ChangeExtension(dbjPath, ".prg");
        var code = File.Exists(prgPath) ? ArrayMemory.FromPrg(File.ReadAllBytes(prgPath)) : null;
        return new DebugInfo(DbjFile.Load(dbjPath), code);
    }

    private VariableInfo Variable(DbjVariable v, VariableKind kind, FunctionInfo? function, IMemoryReader? code)
    {
        VariableLocation location = v.Base is int pointer
            ? new PointerRelativeLocation(pointer, v.Start)
            : new AbsoluteLocation(v.Start);

        if (kind == VariableKind.Parameter && location is AbsoluteLocation { Address: >= ZeroPage.FastCallParametersEnd and < 0x100 } spilled)
        {
            // fastcall parameters past the zero page area go in the static "sstack" object, but the
            // .dbj carries on counting zero page addresses (see PromoteStaticStackParam in Oscar64)
            var sstack = MemoryMap.FirstOrDefault(m => m.Name == "sstack");
            if (sstack is not null)
                location = new AbsoluteLocation(sstack.Start + spilled.Address - ZeroPage.FastCallParametersEnd);
        }
        else if (kind == VariableKind.Parameter && code is not null && function is not null && !function.IsBytecode
            && location is AbsoluteLocation { Address: < ZeroPage.FastCallParametersEnd } zp
            && !Instruction.Walk(code, function.Start, function.End).Any(i => i.ZeroPage >= zp.Address && i.ZeroPage < zp.Address + Math.Max(1, v.End - v.Start)))
        {
            // passed in A/X: the function never touches the zero page address the .dbj gives
            location = new RegisterLocation();
        }

        var declaration = v.References.FirstOrDefault();
        return new VariableInfo
        {
            Name = v.Name,
            Type = Types.Get(v.TypeId),
            Location = location,
            Kind = kind,
            Function = function,
            Enter = v.Enter,
            Leave = v.Leave,
            Source = declaration?.Source,
            DeclarationLine = declaration?.Line ?? 0,
        };
    }

    // ---- addresses, lines and functions

    /// <summary>The function whose code holds <paramref name="address"/>.</summary>
    public FunctionInfo? FunctionAt(int address)
    {
        int lo = 0, hi = Functions.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var f = Functions[mid];
            if (address < f.Start) hi = mid - 1;
            else if (address >= f.End) lo = mid + 1;
            else return f;
        }
        return null;
    }

    /// <summary>The line whose code holds <paramref name="address"/>. Null in a prologue or code without lines.</summary>
    public LineRange? LineAt(int address)
    {
        int lo = 0, hi = _lines.Length - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var l = _lines[mid];
            if (address < l.Start) hi = mid - 1;
            else if (address >= l.End) lo = mid + 1;
            else return l;
        }
        return null;
    }

    /// <summary>The line starting exactly at <paramref name="address"/>, if a line range starts there.</summary>
    public LineRange? LineStartingAt(int address) => LineAt(address) is { } l && l.Start == address ? l : null;

    /// <summary>
    /// The line ranges for a source line, in address order, with ranges that follow on from each
    /// other merged. Each start is somewhere a breakpoint on that line could go.
    /// </summary>
    public IReadOnlyList<LineRange> RangesForLine(string source, int line)
    {
        var path = ResolveSource(source);
        if (path is null)
            return [];

        var result = new List<LineRange>();
        foreach (var l in _lines.Where(l => l.Line == line && SamePath(l.Source, path)))
        {
            if (result.Count > 0 && result[^1].End == l.Start && result[^1].Function == l.Function)
                result[^1] = result[^1] with { End = l.End };
            else
                result.Add(l);
        }
        return result;
    }

    /// <summary>Every source file with line information, as the .dbj names them.</summary>
    public IEnumerable<string> SourceFiles => _lines.Select(l => l.Source).Distinct(PathComparer.Instance);

    /// <summary>The lines in a source file that have code.</summary>
    public IEnumerable<int> LinesWithCode(string source)
    {
        var path = ResolveSource(source);
        return path is null ? [] : _lines.Where(l => SamePath(l.Source, path)).Select(l => l.Line).Distinct().Order();
    }

    /// <summary>
    /// The .dbj's name for a source file: the same path, or failing that the only file with the same
    /// name (for a program built somewhere else).
    /// </summary>
    public string? ResolveSource(string source)
    {
        var files = SourceFiles.ToList();
        var exact = files.FirstOrDefault(f => SamePath(f, source));
        if (exact is not null)
            return exact;

        var name = Path.GetFileName(Normalise(source));
        var byName = files.Where(f => string.Equals(Path.GetFileName(Normalise(f)), name, StringComparison.OrdinalIgnoreCase)).ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>The memory map object holding <paramref name="address"/>, eg a runtime routine with no function entry.</summary>
    public DbjMemory? MemoryObjectAt(int address) =>
        MemoryMap.LastOrDefault(m => address >= m.Start && address < m.End);

    // ---- names

    /// <summary>
    /// The variables visible at a point, innermost first: locals in scope (narrowest first), parameters,
    /// the function's statics, then globals.
    /// </summary>
    public IEnumerable<VariableInfo> VisibleVariables(FunctionInfo? function, int line)
    {
        if (function is not null)
        {
            foreach (var v in function.Locals.Where(v => v.InScopeAt(line)).OrderByDescending(v => v.Enter ?? 0))
                yield return v;
            foreach (var v in function.Parameters)
                yield return v;
            foreach (var v in function.Statics)
                yield return v;
        }
        foreach (var v in Globals.Where(g => g.Kind == VariableKind.Global))
            yield return v;
    }

    public VariableInfo? Lookup(string name, FunctionInfo? function, int line) =>
        VisibleVariables(function, line).FirstOrDefault(v => v.Name == name);

    // ---- paths

    /// <summary>A path with forward slashes, as the .dbj writes them.</summary>
    public static string Normalise(string path) => path.Replace('\\', '/');

    public static bool SamePath(string a, string b) => PathComparer.Instance.Equals(a, b);

    private sealed class PathComparer : IEqualityComparer<string>
    {
        public static PathComparer Instance { get; } = new();
        public bool Equals(string? x, string? y) =>
            string.Equals(x is null ? null : Normalise(x), y is null ? null : Normalise(y), StringComparison.OrdinalIgnoreCase);
        public int GetHashCode(string obj) => StringComparer.OrdinalIgnoreCase.GetHashCode(Normalise(obj));
    }
}
