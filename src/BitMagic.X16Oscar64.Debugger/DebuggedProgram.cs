using BitMagic.X16Oscar64.Settings;

namespace BitMagic.X16Oscar64.Debugger;

/// <summary>
/// One of the programs being debugged: its .prg and debug information, its name on the SD card, and what the
/// debugger needs from them.
/// </summary>
internal sealed class DebuggedProgram
{
    /// <summary>Its path on the SD card, without the leading '/', eg GAME.PRG.</summary>
    public string Name { get; }
    public string PrgPath { get; }
    public byte[] Prg { get; }
    public DebugInfo Info { get; }

    /// <summary>Oscar64's include folder, where crt.c is, to tell the library's code from the program's.</summary>
    public string? LibraryFolder { get; }

    /// <summary>main's first line, or -1 if main is bytecode.</summary>
    public int MainEntry { get; }

    /// <summary>The start of every line range, for stepping into.</summary>
    public int[] AllLineStarts { get; }

    /// <summary>Where the .prg loads, from its header.</summary>
    public int LoadAddress => Prg.Length >= 2 ? Prg[0] | Prg[1] << 8 : -1;

    /// <summary>How much of memory it fills: the .prg without its header.</summary>
    public int Length => Math.Max(0, Prg.Length - 2);

    private DebuggedProgram(string name, string prgPath, byte[] prg, DebugInfo info)
    {
        Name = name;
        PrgPath = prgPath;
        Prg = prg;
        Info = info;

        var startup = info.MemoryMap.FirstOrDefault(m => m.Name == "startup");
        LibraryFolder = startup is null ? null : DebugInfo.Normalise(Path.GetDirectoryName(startup.Source) ?? "");

        var main = info.Functions.FirstOrDefault(f => f.Name == "main")
            ?? throw new Exception($"There's no main in the debug information for '{Path.GetFileName(prgPath)}'.");
        MainEntry = main.IsBytecode ? -1 : main.FirstLineAddress;

        AllLineStarts = info.Functions.Where(f => !f.IsBytecode).SelectMany(f => f.Lines).Select(l => l.Start).Distinct().ToArray();
    }

    /// <summary>Loads a program's .prg and .dbj, from paths relative to <paramref name="basePath"/>.</summary>
    public static DebuggedProgram Load(ProgramFiles files, string basePath)
    {
        var prgPath = Path.GetFullPath(files.Prg, basePath);
        if (!File.Exists(prgPath))
            throw new Exception($"Program '{prgPath}' not found.");

        var dbjPath = files.Dbj is null ? Path.ChangeExtension(prgPath, ".dbj") : Path.GetFullPath(files.Dbj, basePath);
        if (!File.Exists(dbjPath))
            throw new Exception($"No debug information '{dbjPath}': build with Oscar64's -g option.");

        return new DebuggedProgram(files.Name, prgPath, File.ReadAllBytes(prgPath), DebugInfo.Load(dbjPath, prgPath));
    }

    public bool MainIsBytecode => MainEntry < 0;

    /// <summary>Whether a source is the program's own rather than Oscar64's library.</summary>
    public bool IsUserSource(string source) =>
        LibraryFolder is null || !DebugInfo.Normalise(source).StartsWith(LibraryFolder + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a load of <paramref name="length"/> bytes at a debugger address goes over this program.</summary>
    public bool OverlapsLoad(int debuggerAddress, int length) =>
        debuggerAddress <= 0xffff && debuggerAddress < LoadAddress + Length && LoadAddress < debuggerAddress + length;

    /// <summary>Whether a file's bytes, header and all, are this program's.</summary>
    public bool IsThisFile(ReadOnlySpan<byte> file) => file.SequenceEqual(Prg);

    /// <summary>Whether its name on the SD card is this path (with or without the leading '/'), ignoring case.</summary>
    public bool HasName(string sdCardPath) => string.Equals(Name, sdCardPath.TrimStart('/'), StringComparison.OrdinalIgnoreCase);

    public override string ToString() => Name;
}
