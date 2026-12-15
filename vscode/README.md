# BitMagic X16 Oscar64

Debug C programs for the Commander X16 in VS Code, at the level of the C source. Programs are compiled with [Oscar64](https://github.com/drmortalwombat/oscar64) and run on the [BitMagic](https://bitmagic.org) emulator.

- **Breakpoints** on C lines, with conditions (`i == 5`), hit counts and log points (`i={i}`).
- **Stepping** by C line: into, over and out, through recursion. Stepping into a call to your own assembler stops on its first instruction, and from there you step the 6502.
- **The call stack** of C functions, each with its line. Runtime and ROM frames are shown too, greyed out, with the disassembly.
- **Variables** with their real types: integers signed or not, floats, bools, enums by name, pointers (expand to what they point at), arrays (paged), structs. Locals in scope at the line, parameters, the function's statics, and globals. Change them while stopped.
- **Watches and hovers** take C expressions: `p->next->x`, `a[i] * 2`, `*(unsigned int *)&l`, `sizeof(struct Point)`, casts and arithmetic with Oscar64's 16 bit `int`.
- **Stop on a BRK** at the C line it was on, with the call stack and variables as they were. Continue, and it goes on to the X16's monitor as it would on the machine.
- **Several programs** in one session (`programs` in the project file), such as a menu and the game it loads: each is built and put on the SD card, and whichever the X16 loads is the one debugged, its breakpoints set and the others' greyed out.
- **The X16 Screen** tab shows the display and takes your typing, at whatever size suits (fit the tab, or 1x to 3x), and the **X16 Oscar64 Live** view shows where the program is and its globals while it runs.
- Compiler errors and warnings go in the Problems view.
- With the [X16 Reference](https://marketplace.visualstudio.com/items?itemName=yazwh0.bitmagic-x16documentation) installed, **hovers on registers** (`vera.ctrl`, your own register macros, `0x9f25`, `$ffd2` in `__asm`) show their entry in the X16 Programmer's Reference Guide, and `Ctrl+F1` opens it.
- BitMagic's own views (memory, VERA layers, sprites, palette and the rest) work alongside, as they do for assembler.

## Getting started

Open a folder with a C file and press F5, or use **Debug C File on the X16** from the editor's run button. Or run **X16 Oscar64: Create X16 Oscar64 Project** for a program to try it on; with no folder open, the Explorer has a button for it too.

The extension compiles with `-tm=x16 -g -n -O0` into a `build` folder next to the program, then debugs the result. If Oscar64 isn't on your PATH (or set in `bitMagicX16Oscar64.compilerPath`), it offers to download it.

To debug a `.prg` you've built yourself, point `program` at it. It needs Oscar64's `-g`, which writes the `.dbj` debug information next to it.

### The project file

A project's settings go in `oscar64.bitmagic.json`, next to its main C file, which opens in a settings page: what to build (`source`, `compilerArgs`), how to debug it (`stopOnEntry` and the rest below), and the X16 it runs on (the SD card's files, what memory starts as, the ROM). It's a BitMagic project file with the Oscar64 settings in `debugMode.settings`:

```json
{
    "debugMode": {
        "package": "BitMagic.X16Oscar64.Debugger",
        "settings": { "source": "main.c", "compilerArgs": ["-i=include"] }
    },
    "sdCardFiles": [ { "source": "data/*.bin" } ]
}
```

*Create X16 Oscar64 Project* writes one, and *Open Project Settings* offers to in a folder without one. With a project file, its `compilerArgs` are used instead of the `compilerArgs` setting, so the project builds the same anywhere.

For several programs, such as a menu and the game it loads, list them in `programs` instead of `source`, with the same names as a BitMagic project's `files`:

```json
"settings": {
    "programs": [
        { "filename": "menu/menu.c" },
        { "filename": "game/game.c", "outputFilename": "GAMES/GAME.PRG", "compilerArgs": ["-dLEVELS=8"] }
    ]
}
```

F5 builds them all, puts each on the SD card as its `outputFilename` (the `.prg`'s name in capitals if not given), and runs the first. Whichever the X16 then loads, typed or from your code, is the one debugged. The repository's [`samples/menu-and-game`](https://github.com/Yazwh0/BitMagic.X16Oscar64/tree/main/samples/menu-and-game) is a menu that loads and runs the game.

### launch.json

With a project file, a configuration only needs to name it; its own settings win over the project's:

```json
{
    "type": "oscar64",
    "request": "launch",
    "name": "Debug on the X16",
    "project": "${workspaceFolder}/oscar64.bitmagic.json"
}
```

| Option | |
|---|---|
| `program` | The C file to compile, or a `.prg` with its `.dbj`. The project's `source` if not given. |
| `project` | An `oscar64.bitmagic.json`, or a BitMagic `project.json` to take only the ROM, SD card and so on from. The `oscar64.bitmagic.json` in the program's folder or one above if not given. |
| `compile` | Compile first (default true). |
| `compilerArgs` | Extra Oscar64 arguments, after the project's (or the `bitMagicX16Oscar64.compilerArgs` setting's). An `-O` option replaces `-O0`. |
| `outputFolder` | Where the `.prg` and `.dbj` go; `build` next to the program by default. |
| `stopOnEntry` | Stop on `main`'s first line. |
| `run` | Load the program at BASIC's READY and RUN it (default true). |
| `onProgramEnd` | `ready` (default) or `terminate` when `main` returns. |
| `renderOnStop` | Draw the whole screen when stopping, so output shows straight away (default true). |
| `romFile` | The ROM to use, if not BitMagic's. |
| `sourceFolder` | Where to find sources when the `.dbj`'s paths don't exist here. |

## Registers and the X16 Reference

With the [X16 Reference](https://marketplace.visualstudio.com/items?itemName=yazwh0.bitmagic-x16documentation) extension installed, hovering over a register in your C shows its entry in the X16 Programmer's Reference Guide, and `Ctrl+F1` opens it beside your code:

```c
#include <cx16/vera.h>
#define MY_CTRL (*(volatile char *)0x9f25)

vera.ctrl = 0;          // ctrl in VERA, at $9F25: VERA's CTRL register
vera.dcborder = 2;      // DC_BORDER, $9F2C
MY_CTRL = 1;            // your own register macro
__asm { jsr $ffd2 }     // the kernal's BSOUT (CHROUT)
```

The extension works out the addresses from the headers: `#define NAME (*(TYPE *)ADDRESS)` macros, and the fields of the struct one points at (`vera` is `VERA` at `$9F20`). It reads Oscar64's own headers, those beside your file and those in `-i=` folders from `bitMagicX16Oscar64.compilerArgs`, so there's no need to build first. Numbers are only looked up when they're I/O (`$9F00` to `$9FFF`) or kernal (`$FE00` to `$FFFF`) addresses.

It only does this in files for the X16: those that include a `cx16/` header, or that a build in the workspace used. Other C you have open is left alone.

## Commands and settings

| Command | |
|---|---|
| Debug C File on the X16 | Compile the open C file and debug it. Also on the editor's run button. |
| Run C File on the X16 | The same, without debugging. |
| Compile C File with Oscar64 | Just compile, with the messages in the Problems view. |
| Show the X16 Screen | Open the X16 Screen tab. |
| Create X16 Oscar64 Project | Write a `main.c`, its `oscar64.bitmagic.json` and a `launch.json` into a folder, to try it on, and a `cspell.json` with Oscar64's and the X16's words (`dcborder`, `__striped` and the rest) so Code Spell Checker doesn't flag them. Also in the Explorer when no folder is open. |
| Open Project Settings | Open the project's `oscar64.bitmagic.json` in its settings page, offering to create one if there isn't one. Also in the Explorer's menu on the file, and at the top of it when it's open as JSON. |
| Open Project Settings as JSON | Open the project file as text, from its settings page. |

| Setting | |
|---|---|
| `bitMagicX16Oscar64.compilerPath` | `oscar64.exe`, or the folder it's in. If empty, `oscar64` on the PATH, or else the extension offers to download it. |
| `bitMagicX16Oscar64.compilerArgs` | Oscar64 arguments for every build, eg `["-i=include"]`. |
| `bitMagicX16Oscar64.showRunButtons` | Show the Debug and Run buttons in the editor title for C files (default true). |
| `bitMagicX16Oscar64.openScreen` | Open the X16 Screen tab when a program starts debugging (default true). |
| `bitMagicX16Oscar64.screenScale` | How big the X16 Screen tab draws the display: `fit` the tab (default), or `1`, `2` or `3` times 640x480. Also the Scale dropdown in the tab. |
| `bitMagicX16Oscar64.debugModePath` | A debugger build to use instead of the extension's, for working on the debugger. |

## Good to know

- Build with `-O0` (the default here). With optimisation Oscar64 inlines functions and keeps locals in registers, so they can't be shown, and stepping jumps about.
- Even at `-O0` Oscar64 reorders a little: in a `for` loop the increment can run before the body's first line, so the loop variable already reads one more.
- A function with one parameter gets it in the A and X registers, so after the first line it's shown as "not available".
- Bytecode (`-bc`) can't be debugged. You'll get a warning listing the bytecode functions; `__native` functions in a bytecode build still can be.
- Unions are shown as bytes, as Oscar64 doesn't describe their members.
- *Open Disassembly View* on a C frame shows its machine code, but not yet with the C lines between the instructions or the C names of globals. Stepping there still goes a C line at a time; single instruction steps work once you're in your own assembler.

## Requirements

The [BitMagic](https://marketplace.visualstudio.com/items?itemName=yazwh0.bitmagic) extension, which is installed with this one, with an X16D new enough to tell debug modes about loads (the release after 0.1.94), and Windows for the downloaded Oscar64 (elsewhere, build Oscar64 and set `bitMagicX16Oscar64.compilerPath`).

## Licence

GPL-3.0, the same as BitMagic.
