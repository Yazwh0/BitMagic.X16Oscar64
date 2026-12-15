using System.ComponentModel;

namespace BitMagic.X16Oscar64.Settings;

/// <summary>
/// The <c>settings</c> of a project's <c>debugMode</c>: in an oscar64.bitmagic.json, or what the VS Code extension
/// sends. The build settings are the extension's; the debugger only uses <see cref="Source"/> and
/// <see cref="OutputFolder"/> to find the .prg when <see cref="Program"/> isn't given. Keys are matched
/// ignoring case, so <c>stopOnEntry</c> sets <see cref="StopOnEntry"/>.
/// </summary>
public sealed class OscarSettings
{
    public const string BuildCategory = "Build";
    public const string DebuggingCategory = "Debugging";

    [Category(BuildCategory)]
    [Description("The C file to compile: the one with main in it. Relative to the project's folder. For several programs, use programs instead.")]
    [EditorHint(EditorKind.File, Filter = ["c", "cpp"])]
    public string? Source { get; set; }

    [Category(BuildCategory)]
    [Description("Several programs to build and debug in one session, eg a menu and the game it loads. Each is put on the SD card, and whichever is loaded is the one debugged. Use this or source.")]
    public ProgramSettings[] Programs { get; set; } = [];

    [Category(BuildCategory)]
    [Description("Where the .prg and its .dbj go. A build folder next to the source if not given.")]
    [EditorHint(EditorKind.Folder)]
    public string? OutputFolder { get; set; }

    [Category(BuildCategory)]
    [Description("Extra arguments for Oscar64, eg -i=include or -dDEBUG. -tm=x16, -g and -n are always passed, and -O0 unless an -O option is given here.")]
    public string[] CompilerArgs { get; set; } = [];

    [Category(DebuggingCategory)]
    [Description("The .prg to debug, built by Oscar64 with -g. Worked out from the source and output folder if not given.")]
    [EditorHint(EditorKind.File, Filter = ["prg"])]
    public string? Program { get; set; }

    [Category(DebuggingCategory)]
    [Description("The debug information. The .dbj next to the program if not given.")]
    [EditorHint(EditorKind.File, Filter = ["dbj"])]
    public string? Dbj { get; set; }

    [Category(DebuggingCategory)]
    [Description("Stop on main's first line.")]
    public bool StopOnEntry { get; set; }

    [Category(DebuggingCategory)]
    [Description("Load the program at BASIC's READY and RUN it. If off, it's debugged once something else runs it.")]
    public bool Run { get; set; } = true;

    [Category(DebuggingCategory)]
    [Description("What happens when main returns: carry on at BASIC's READY, or end the debug session.")]
    [SchemaEnum("ready", "terminate")]
    public string OnProgramEnd { get; set; } = "ready";

    [Category(DebuggingCategory)]
    [Description("Draw the whole screen when stopping, so output shows straight away rather than when the beam next gets to it.")]
    public bool RenderOnStop { get; set; } = true;

    [Category(DebuggingCategory)]
    [Description("Where to find sources whose path in the .dbj doesn't exist here (a program built on another machine): by file name, in this folder.")]
    [EditorHint(EditorKind.Folder)]
    public string? SourceFolder { get; set; }

    public bool TerminateAtEnd => string.Equals(OnProgramEnd, "terminate", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The .prg to debug: <see cref="Program"/>, or what building <see cref="Source"/> makes, which is
    /// <c>&lt;stem&gt;.prg</c> in <see cref="OutputFolder"/> (a build folder next to the source if not given).
    /// Null if neither is set. Relative paths stay relative, to the same folder as the settings'.
    /// </summary>
    public string? ProgramFile()
    {
        if (!string.IsNullOrWhiteSpace(Program))
            return Program;

        return string.IsNullOrWhiteSpace(Source) ? null : BuiltPrg(Source);
    }

    /// <summary>What building a C file makes: <c>&lt;stem&gt;.prg</c> in <see cref="OutputFolder"/>, or a build folder next to it.</summary>
    private string BuiltPrg(string source)
    {
        var folder = string.IsNullOrWhiteSpace(OutputFolder)
            ? Path.Combine(Path.GetDirectoryName(source) ?? "", "build")
            : OutputFolder;

        return Path.Combine(folder, Path.GetFileNameWithoutExtension(source) + ".prg");
    }

    /// <summary>
    /// The programs to debug: each of <see cref="Programs"/>, or the one <see cref="ProgramFile"/> gives. Empty if
    /// there are none.
    /// </summary>
    public IReadOnlyList<ProgramFiles> ProgramList()
    {
        if (Programs.Length == 0)
            return ProgramFile() is { } prg ? [new ProgramFiles(SdCardName(null, prg), prg, string.IsNullOrWhiteSpace(Dbj) ? null : Dbj)] : [];

        var list = new List<ProgramFiles>();
        foreach (var p in Programs)
        {
            var prg = !string.IsNullOrWhiteSpace(p.Program) ? p.Program
                : !string.IsNullOrWhiteSpace(p.Filename) ? BuiltPrg(p.Filename)
                : throw new Exception("Each of programs needs its filename: the C file with main in it.");
            list.Add(new ProgramFiles(SdCardName(p.OutputFilename, prg), prg, null));
        }
        return list;
    }

    /// <summary>A program's path on the SD card: its outputFilename, or its .prg's name in capitals; without a leading '/'.</summary>
    public static string SdCardName(string? outputFilename, string prg) =>
        string.IsNullOrWhiteSpace(outputFilename)
            ? Path.GetFileName(prg).ToUpperInvariant()
            : outputFilename.Replace('\\', '/').TrimStart('/');
}
