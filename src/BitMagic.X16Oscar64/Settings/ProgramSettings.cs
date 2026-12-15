using System.ComponentModel;

namespace BitMagic.X16Oscar64.Settings;

/// <summary>
/// One of several programs debugged in one session (<see cref="OscarSettings.Programs"/>), eg a menu and the game
/// it loads. The names are those of BitMagic's <c>files</c>, which do the same for .bmasm.
/// </summary>
public sealed class ProgramSettings
{
    [Description("The C file to compile: the one with main in it. Relative to the project's folder.")]
    [EditorHint(EditorKind.File, Filter = ["c", "cpp"])]
    [SchemaRequired]
    public string? Filename { get; set; }

    [Description("Its name on the SD card, eg GAME.PRG or GAMES/GAME.PRG. The source's name with .PRG if not given.")]
    public string? OutputFilename { get; set; }

    [Description("Extra Oscar64 arguments for this program, after compilerArgs.")]
    public string[] CompilerArgs { get; set; } = [];

    [Description("The .prg to debug, if not the one the source builds: built by Oscar64 with -g, with its .dbj next to it.")]
    [EditorHint(EditorKind.File, Filter = ["prg"])]
    public string? Program { get; set; }
}

/// <summary>
/// A program to debug, as the debugger needs it.
/// </summary>
/// <param name="Name">its path on the SD card, without the leading '/', eg GAME.PRG or GAMES/GAME.PRG</param>
/// <param name="Prg">the .prg, relative to the project's folder unless absolute</param>
/// <param name="Dbj">the debug information, if it isn't the .dbj next to the .prg</param>
public sealed record ProgramFiles(string Name, string Prg, string? Dbj);
