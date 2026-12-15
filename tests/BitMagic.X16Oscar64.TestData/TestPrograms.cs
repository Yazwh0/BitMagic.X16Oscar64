namespace BitMagic.X16Oscar64.TestData;

/// <summary>A program to compile: the output name, the source in tests/programs, and Oscar64's options.</summary>
internal sealed record ProgramBuild(string Name, string Source, string Options);

/// <summary>
/// A memory snapshot: run <see cref="Program"/> and save memory the <see cref="Hit"/>th time it
/// reaches the start of the line containing <see cref="LineText"/>.
/// </summary>
internal sealed record SnapshotSpec(string Name, string Program, string LineText, int Hit);

internal static class TestPrograms
{
    /// <summary>The Oscar64 release the tests are made with. Changing it can move addresses the tests rely on.</summary>
    public const string Oscar64Version = "v1.32.273";

    public static readonly ProgramBuild[] Builds =
    [
        new("types_o0", "types.c", "-tm=x16 -n -g -O0"),
        new("types_o2", "types.c", "-tm=x16 -n -g -O2"),
        new("mixed_bc", "mixed.c", "-tm=x16 -bc -g -O0"),
        new("asm_o0", "asm.c", "-tm=x16 -n -g -O0"),
        new("brk_o0", "brk.c", "-tm=x16 -n -g -O0"),
        // two programs to load at the prompt, one after the other
        new("menu", "menu.c", "-tm=x16 -n -g -O0"),
        new("game", "game.c", "-tm=x16 -n -g -O0"),
        // the extension's sample (written by vscode/src/template.ts), for the test of the extension's project
        new("hello", "../../samples/hello/main.c", "-tm=x16 -g -n -O0"),
        // the sample of several programs: the menu loads and runs the game itself
        new("sample_menu", "../../samples/menu-and-game/menu.c", "-tm=x16 -g -n -O0"),
        new("sample_game", "../../samples/menu-and-game/game.c", "-tm=x16 -g -n -O0"),
    ];

    public static readonly SnapshotSpec[] Snapshots =
    [
        new("main_end", "types_o0", "return 0;", 1),
        new("factorial_depth5", "types_o0", "if (n <= 1)", 5),
        new("bigframe_depth3", "types_o0", "if (n > 0)", 3),
        new("nested", "types_o0", "gInt += outer;", 1),
        new("sumarray_i3", "types_o0", "sum += a[i];", 4),
        new("manyparams", "types_o0", "total += (long)g;", 1),
    ];
}
