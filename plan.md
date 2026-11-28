# BitMagic.X16Oscar64: debugging Oscar64 C programs in VSCode

Debug C programs compiled with [Oscar64](https://github.com/drmortalwombat/oscar64) for the Commander X16, at the level of the C source: breakpoints on C lines, stepping by line, the call stack, and locals, parameters and globals shown with their real types. It's built the same way as `BitMagic.X16Basic`, as a *debug mode* plug-in for BitMagic's debugger (X16D), plus a small VSCode extension.

This plan is written to be picked up cold, so it carries the background as well as the steps.

## Background

### BitMagic and debug modes

- BitMagic (`C:\Documents\Source\BitMagic`, a superproject of git submodules) is a Commander X16 toolchain for VSCode: an emulator (X16E, core in hand-written x64 assembly), a debugger (X16D, a DAP server) and the `BitMagic.VSC` extension. See its `CLAUDE.md`, in particular: never commit or push there without an explicit instruction, and Debug builds need MSBuild x64 (the emulator core is a C++/MASM project).
- X16D has a plug-in point, a **debug mode**, that lets it debug something other than 6502 code without knowing about it. It's in `BitMagic.X16Debugger/BitMagic.X16Debugger/Modes/`:
  - `IX16DebugMode`: `Name`, `ApiVersion` (must equal `DebugModeApi.Version`, currently 1), `Launch(host, settings)`, `OnSystemBreakpoint(debuggerAddress)` returning a `DebugModeStop` (carry on, stop for a breakpoint or step, raise an exception, or end), DAP handlers that return null to fall back to X16D (`SetBreakpoints`, `StackTrace`, `Scopes`, `Variables`, `SetVariable`, `Evaluate`, `Source`), `Step(kind)` (return true if the mode will stop by itself), `Continue()`, and `CustomRequest(command, args)` for the `x16Mode` DAP request.
  - `IX16DebugHost`: the `Emulator`, a logger, the project's base path, `NewId()`, `SendEvent()`, `SetSystemBreakpoint(debuggerAddress, set)` (a breakpoint that calls the mode instead of stopping; the address includes the bank, eg `0x04CC36`), and `RomSymbolsFile(bank)`.
  - Loading: the project's `debugMode` names an `assembly` (a DLL path) or a NuGet `package` (downloaded once into `%LOCALAPPDATA%\BitMagic\DebugModes`), with `settings` passed to the mode. Since BitMagic.X16Debugger PR #16, a mode loads on any X16D with the same `ApiVersion`, whatever the BitMagic build number.
  - Performance: when a system breakpoint is the mode's and it says carry on, X16D goes straight back into the emulator (`ModeCarriesOn`), so a breakpoint on every line is cheap. Without a mode, nothing changes.
  - `X16D --headless` runs without the emulator window (for tests).
- X16D's own requests that a mode can lean on: `getScreen` (PNG of the display), `keyboardInput`, `mouseInput`, memory reads and writes, the disassembly and the usual views. **X16D's custom responses are PascalCase** (`Display`, `Result`): read them that way from TypeScript. The C# DAP client matches names whatever their case, so tests won't catch a mismatch.

### The reference implementation: BitMagic.X16Basic

`C:\Documents\Source\BitMagic.X16Basic` (https://github.com/Yazwh0/BitMagic.X16Basic) does all of this for X16 BASIC and is the pattern to copy. Its layout:

- `src/BitMagic.X16Basic`: the language library, with no BitMagic dependency (tokeniser, decoders, expression evaluator).
- `src/BitMagic.X16Basic.Debugger`: the debug mode. References `BitMagic.X16Debugger` with `Private="false" PrivateAssets="all"` (or the NuGet package with `ExcludeAssets="runtime"`), so it ships no BitMagic binaries.
- `src/BitMagic.X16Basic.Tool`: a command line tool, bundled in the extension and packed as a .NET tool.
- `tests/`: unit tests; ROM tests that run code on the BitMagic emulator directly (`RomMachine`); and DAP tests (`DapClient`) that start X16D with `--headless`, launch a project and drive it as VSCode would.
- `vscode/`: the extension. Its launch type writes an X16D project with `debugMode` set to the bundled mode, then hands VSCode a `bmasm` configuration so BitMagic's own adapter runs it. It depends on the BitMagic extension (`extensionDependencies`) and activates it early so its X16D update check runs before debugging. It also has an X16 Screen tab (display and typing) and a live view.
- `Directory.Build.props`: `UseLocalBitMagic` picks a `../BitMagic` checkout if there is one, otherwise NuGet packages at `BitMagicPackageVersion`; `Directory.Build.user.props` (gitignored) overrides it per machine.
- `.github/workflows/workflow.yml`: build and test on push and PR; a `v*` tag publishes the NuGet packages (trusted publishing, `NUGET_USER` secret), the extension to the VS Marketplace (trusted publishing, `vsce publish --oidc`, vsce 4.1.1) and Open VSX (trusted publishing, `ovsx publish --trusted-publishing`). The policies on nuget.org, the Marketplace and Open VSX name the workflow file and repository, so a new repo needs its own.
- Licence GPL-3.0, the same as BitMagic (`LICENSE.txt`, `"license": "GPL-3.0-or-later"` in the extension).

### What Oscar64 gives a debugger

Oscar64 has an X16 target (`-tm=x16`, code from `$0800` to `$9F00`). With `-g` it writes a `.dbj` JSON file alongside the `.prg`. Sources: the manual (`oscar64.md`, "Complete debug information .dbj") and the writer, `Compiler.cpp` `WriteDbjFile` and `Linker.cpp`.

Top-level sections:

- **memory**: the memory map, each object with `name`, `start`, `end` (exclusive), linkage `type`, and the `source` file and `line` that declared it.
- **variables**: globals and statics, with `name`, `start`, `end` and `typeid`.
- **functions**: `name`, `start`, `end`, `source`, `line`, then:
  - `lines`: `start`, `end`, `source`, `line` for each source line's code;
  - `variables`: locals and parameters, with `name`, `start`, `end`, `typeid`, `enter` and `leave` (the lines it's in scope for), and for stack variables `base`, the zero-page address of the pointer the offsets are from.
- **types**: each with a `typeid`, `name`, `size` and `type`: `int`, `uint`, `float`, `bool`, `enum` (with `members`), `ptr`, `ref`, `rref`, `array` (`eid` is the element type), `struct` and `union` (with `members`).

How locals are located (from `WriteDbjFile`):

- **fastcall parameters**: absolute zero-page addresses from `BC_REG_FPARAMS`, no `base`.
- **frame pointer functions**: `start`/`end` are offsets from the pointer at `base` = `BC_REG_LOCALS`.
- **other stack variables**: offsets from the pointer at `base` = `BC_REG_STACK`.
- **placed locals** (static or zero page): absolute addresses.
- **promoted locals** (turned into temporaries by the optimiser) are **left out entirely**.

Zero page on the X16 target (`Compiler.cpp`, `ParseSource`): `BC_REG_WORK_Y` `$22`, `BC_REG_WORK` `$23`, `BC_REG_FPARAMS` `$2D` to `$38`, `BC_REG_IP` `$39`, `BC_REG_ACCU` `$3B`, `BC_REG_ADDR` `$3F`, `BC_REG_STACK` `$43`, `BC_REG_LOCALS` `$45`, `BC_REG_TMP` `$47`, `BC_REG_TMP_SAVED` `$67`. The `.dbj` gives `base` itself, so read it from there rather than hard-coding.

Other facts:

- Native code is the default (`-n`). Bytecode (`-bc`, or functions without `__native` in a bytecode build) runs through an interpreter linked into the program; debugging that would mean following the interpreter's IP (`BC_REG_IP`), much as the BASIC mode follows BASIC. **Not supported**: the debugger detects bytecode functions and warns (see Phase 2).
- The manual recommends `-n -g -O0` for source-level debugging. With optimisation, promoted locals vanish from the `.dbj` and inlining makes stepping jump around.
- The format is Oscar64's own and changes with releases, so keep the reader tolerant (ignore unknown fields, don't assume field order) and note the Oscar64 version the tests were made with.
- Oscar64 isn't installed on this machine. Latest release when this was written: v1.32.273 (`oscar64.zip` on GitHub releases). Running a downloaded compiler needs the user's say-so.

## Goals

1. Breakpoints on C lines, with conditions, hit counts and log points.
2. Stepping by C line: into (into a called C function), over (a call runs without stopping) and out (to the caller).
3. The call stack of C functions, each with the line it's on.
4. Locals and parameters (in scope at that line), globals and statics, shown by type: integers signed or not, floats, bools, enums by name, pointers (with the value they point at, expandable), arrays (expandable, paged), structs and unions (expandable members).
5. Watches and hovers taking C expressions: names, members (`p.x`, `p->x`), array elements, `*ptr`, casts, arithmetic.
6. Changing variables while stopped.
7. Stepping into code with no line info (assembler, the runtime library) hands over to X16D's normal 6502 debugging, as BASIC's `SYS` does.
8. A VSCode extension: an `oscar64` launch type that compiles (optional) and debugs, the X16 Screen tab, and editor niceties only where cheap (C editing itself is left to the C/C++ extension).

Not supported: bytecode functions (detected and warned about, never debugged). Not at first: optimised builds beyond what the `.dbj` supports, C++ features beyond structs (classes, references and templates appear in the type list; show what's there, don't chase it).

## Plan

### Phase 0: confirm the facts (do this first)

- Get Oscar64 (ask the user before running a downloaded binary, or have them install it) and compile a test program for the X16 with `-n -g -O0`, and again with `-O2`: globals, statics, a struct, an array, a pointer, an enum, a float, nested blocks with their own locals, a recursive function, a function with many parameters (to see fastcall versus stack), and one marked `__native` in a `-bc` build.
- Read the `.dbj` and check it against the summary above: the shape of each section, where the line ranges point, how `base` offsets work (relative to the pointer's value at which moment: function entry, or after the prologue), how `enter`/`leave` relate to the `lines`, and what the optimised build leaves out.
- Run the program on BitMagic (a project with `directRun`, or the PRG on the SD card) and check by hand, at a few line starts, that reading `[base pointer] + offset` gives the expected values.
- Write up anything that differs from this plan before going on.

### Phase 0 findings (2026-11-27, Oscar64 v1.32.273)

Setup: test programs are `tests/programs/types.c` (native, built `-O0` and `-O2`) and `mixed.c` (`-bc` with one `__native` function). Phase 0 used a throwaway probe that ran a PRG on the BitMagic emulator headless (boot the ROM to READY, copy the PRG to `$0801`, start at `$080D`, the stub's `SYS 2061`) and dumped memory at chosen PCs; that's now the TestData tool (see Phase 1). Every value checked at `-O0` matched the source: ints, longs, unsigned, floats (IEEE-754 single, little endian), structs, arrays, pointers, statics, recursion.

What differs from the plan or adds to it:

- **Most locals aren't on a stack at all.** Locals in functions that aren't recursive are placed at fixed addresses (top of RAM, `$9Exx`), overlaid by call graph, and given as absolute `start`/`end` with `enter`/`leave` and no `base`. Callers and callees never overlap, so an outer frame's locals can be read at the same addresses. Only recursive functions (and big frames) use the soft stack.
- **Stack offsets are from `[$43]` after the prologue.** The prologue does `SP -= framesize`; at the first line `[base] + start` is right (checked through five levels of `factorial`). Parameters sit above the locals in the same frame (`n` at `+8`, `result` at `+4`).
- **Frame pointer functions** (`base` = `$45`, seen with a 300 byte local array) keep `FP = SP + 4` after saving the caller's `FP` at `FP - 2` and `$67/$68` at `FP - 4`. So the caller's `FP` is the word at `[FP] - 2`.
- **Outer frame bases**: the caller's `[$43]` is the callee's plus the callee's frame size, which isn't in the `.dbj`. It's the immediate(s) in the prologue (`SEC; LDA $43; SBC #lo; STA $43; ...`), so read it from the code at the function's `start`. With a frame pointer there's a second `SBC` after setting up `FP` (seen as 4 bytes); take both.
- **One-parameter functions take it in A/X, not at `$2D`.** `square(int v)` and `nested(int depth)` are called with `LDA #lo; LDX #hi; JSR`, but the `.dbj` still says `$2D`. The value only exists in registers at entry and is gone after first use. Detect it (the function's code never touches the claimed zero-page address) and show the parameter as unavailable rather than a stale value. Functions with two or more parameters do use `$2D` upwards, packed by byte as the `.dbj` says (checked with seven mixed-size parameters), but those bytes are scratch too and may be overwritten later in the function.
- **Line ranges.** The `lines` aren't in source order and a line can have several ranges (`main`'s lines interleave, loops come back to their header). The prologue (from the function's `start` to its first line range) has no line. So "first address of each line" means the lowest-address start of each run, and the breakpoint for function entry goes on its first line range, not on `start`.
- **Types the writer leaves short:**
  - unions have no `type` and no `members`, only `name` and `size` (`Compiler.cpp` falls through to the default case): show the bytes;
  - the enum `Colour` came out with an empty `members` list, while the library's `IOCharMap` had all of them; cause not found yet, so fall back to the number;
  - `char` is unsigned by default (`uint`, size 1);
  - many types with `size` 0 and no `type` (void, functions);
  - statics in functions (`calls`) are listed with the globals, not under their function, so two with the same name would clash: tell them apart by the `references` source line falling inside a function.
- **Fastcall parameters past `$38` are in `sstack`**, not where the `.dbj` says. Only 12 bytes (`$2D` to `$38`) are in zero page; the rest go in the module's static `sstack` object (in the memory map) at `address - $39`, but the writer carries on numbering zero page (`g` in `manyParams` says `$39`, it's at `sstack + 0`). Found in Phase 1; the library corrects it.
- **Code moves even at `-O0`.** In `for (char i = 0; i < n; i++) sum += a[i];` the `i++` is placed before the body and the `.dbj` counts it as the `for` line, so at the start of the body line `i` is already one on. Worth a note in the docs.
- **`main` has a frame too**: 4 bytes of stack for `printf`'s arguments, so the prologue reader matters for `main` as well.
- **Globals nobody uses are dropped**, even at `-O0`.
- **`-O2`**: most small functions are inlined away (only `main`, `counter` and `bigFrame` remain), `main`'s locals vanish, unused globals go, and `bigFrame` loses its frame pointer. Matches the plan's warnings.
- **Bytecode**: bytecode functions have an empty `lines` list, which is how to detect them. A native function called from bytecode has the interpreter as its return address (`$263E` here), not the caller; the bytecode IP at `$39` points just after the call (`$0A1C`), so a later version could map it to a line. The `.dbj` gives bytecode locals `base` `$43`, but the code addresses them from `FP`: another reason to leave bytecode alone. Decision: bytecode isn't supported, only detected and warned about.
- **Startup**: the PRG starts with the usual BASIC stub at `$0801` and code at `$080D`. Running it straight from memory works. A BitMagic project with `sdCardFiles` plus `autobootFile` gave `?FILE NOT FOUND`; look into that in Phase 4 before relying on autoboot.
- **X16M has no headless option**: `launch_project` always opens the emulator window. Use the headless emulator (as the TestData tool does) or X16D `--headless` (DAP tests) for automated checks.

### Phase 1: the library (`src/BitMagic.X16Oscar64`, no BitMagic dependency)

**Done** (2026-11-27). `DebugInfo.Load(dbj, prg)` reads the `.dbj` (`Dbj/DbjFile`) and checks it against the code in the `.prg`: register parameters, `sstack` parameters and prologues (`Code/Prologue`). `CallStack.Walk` unwinds by JSR return addresses, checking each against the function it returns from, and undoes each prologue to give the callers' `$43`/`$45`. `Values/ValueFormatter` shows values and children (paged arrays; pointers to structs expand to the members). `Expressions/Evaluator` handles names, `.`, `->`, `[]`, `*`, `&`, casts, `sizeof`, arithmetic, comparisons, logic and `?:` with Oscar64's sizes, and `Assign` for `SetVariable`; `ScopeContext` resolves names for a frame. 122 tests in `tests/BitMagic.X16Oscar64.Tests`.

Test data isn't in git. `tests/BitMagic.X16Oscar64.TestData` makes it, and the unit test project runs it before building when `tests/programs/*.c` or the tool have changed (stamp `tests/programs/out/.generated`):
- compiles the programs (list in its `TestPrograms.cs`) into `tests/programs/out` with Oscar64 v1.32.273: `OSCAR64` if set, otherwise the release downloaded once into `%LOCALAPPDATA%\BitMagic\Oscar64\v1.32.273` (Windows only; elsewhere set `OSCAR64`);
- runs `types_o0` on the emulator (from the BitMagic.X16Emulator NuGet package, so no MSBuild) and saves 64K snapshots plus registers into `tests/programs/snapshots`, each at the Nth time a line starts. Lines are found by their text and addresses come from the `.dbj`, so editing `types.c` doesn't break them. Needs a ROM with `rom.bin` and `basic.sym`: `X16_ROM_DIR`, or `X16RomDirectory` (`../x16-rom/build/x16`). Without one the snapshots are skipped and the tests that need them are inconclusive.

Tests avoid fixed addresses (`AddressOf("gInt")` rather than `0x22CE`), so a different Oscar64 mostly still passes, but the pin is what's tested. Original notes:

- `.dbj` reader: a model of memory, variables, functions, lines and types (System.Text.Json, tolerant).
- Address to line, line to addresses (for breakpoints: the first address of each line), address to function.
- Variable location resolution: absolute, fastcall zero page, or base pointer plus offset, given a memory reader.
- A value decoder from type plus bytes to display text and children (struct members, array elements in pages, pointer targets).
- A C expression evaluator for watches and conditions: identifiers resolved through scope (locals in scope at the line, then globals), `.`, `->`, `[]`, unary `*` and `&`, casts to known types, arithmetic and comparisons with C's integer rules at the type's size, and assignment targets for `SetVariable`.
- Unit tests on `.dbj` files built from the test programs, plus hand-made ones for edge cases.

### Phase 2: the debug mode (`src/BitMagic.X16Oscar64.Debugger`)

**Mostly done** (2026-11-27). `Oscar64DebugMode` with settings `program` (the .prg), `dbj` (default next to it), `run` (default true), `stopOnEntry`, `onProgramEnd` (`ready`/`terminate`), `renderOnStop`, `sourceFolder` (finds sources by name when the .dbj's paths don't exist here).
- Starting: at BASIC's READY (`nmain`, found by its code pattern in ROM bank 4, so no symbols needed) it copies the .prg in and has EXEC type `RUN`; the stub's `SYS 2061` does the rest. No SD card or autoboot involved. EXEC's variables are in RAM bank 0, which `nmain` hasn't selected yet when it's hit: write them there explicitly. A system breakpoint on `main`'s first line says it has started (and stops on entry); one on `main`'s return address (in crt.c's `startup`, found by walking the stack at that point) says it has finished.
- System breakpoints on demand, not on every line (decided): the user's breakpoints (every range start of the line), plus while stepping all line starts (into) or the current function's (over), and the return address (over, out). So the program runs at full speed between stops; no measurement needed.
- Oscar64 runs a line in several ranges, even at -O0. Arriving at a later range of the same line in the same frame (same CPU and soft stack pointers, higher address) isn't a new visit: steps and breakpoints carry on through it.
- Breakpoints: conditions, hit counts and log points (`{expression}`), as in the BASIC mode; a line without code moves to the next line with code; bytecode functions get an unverified breakpoint saying why (found by the function the line is in, as bytecode has no lines). Other files (not C, not in the program) are left to X16D.
- Stack from `CallStack.Walk`, C frames with source and the rest (runtime, ROM, startup) as subtle frames with a disassembly address. Stopped somewhere with no C frame at all, X16D's own stack is used.
- Scopes: Locals (parameters, then locals in scope), Statics (the function's), Globals (the program's own, not the library's), CPU (registers, `$43`/`$45`, RAM bank). Arrays are paged, structs and pointers expand, each with an `evaluateName`, `memoryReference` for lvalues, and hex display. `SetVariable` and `Evaluate` (watch, hover, REPL; hover and REPL fall back to X16D on a C error) through the library's evaluator.
- A warning at launch lists the program's bytecode functions.

- Stepping into assembler (goal 7): step into also sets breakpoints where the line's JSRs go into the program's own code without lines (a NATIVE_CODE object from a user source, eg an `__asm` function), so it stops on the first instruction and X16D's 6502 stepping takes over. Calls into Oscar64's runtime and the ROM are run through. Watches still see globals there.
- `CustomRequest("live")`: running, the function and (in the program's own code) the source line, and the program's globals.

- A BRK in the program stops as an exception at its C line: a system breakpoint where the KERNAL's BRK vector (CBINV, `$0316`, read once main starts) points; the BRK is found on the stack (a P with the B flag, then an address just after a `$00` in the program's code) and is the top frame until the program runs on. Needed because X16D's own BRK exception filter is off by default. A BRK that isn't the program's goes on to the monitor.

Original notes:

- `Launch`: read the settings (the `.dbj` path, or the `.prg` with `.dbj` next to it; source folder for relative paths), load the `.dbj`, and set system breakpoints on the first address of every line (or only where needed: see below).
- `OnSystemBreakpoint`: work out the line and function, then decide: breakpoint (with condition, hit count, log point), step completion, or carry on. Keep the carry-on path cheap: X16D's fast path already makes this quick, but avoid allocation per hit.
- Stepping: into stops at the next line start anywhere; over compares call depth (the CPU stack pointer at the line start, or a count of entered functions) so callees run through; out runs until the depth is lower. A call into code without line info (runtime, assembler) runs through on over; on into, hand over to X16D's 6502 stepping, as the BASIC mode does with `SYS`.
- `StackTrace`: walk the CPU stack's JSR return addresses, map each to a function and line (return address minus 3 is the JSR), and skip frames without line info or show them as assembler. For each C frame work out its base pointer value for locals (Phase 0 decides how: frame pointer saved in the frame, or stack pointer arithmetic).
- `Scopes`/`Variables`: Locals (in scope by `enter`/`leave`), Parameters, Globals (and statics), plus a Registers or zero page view for the compiler's work registers if useful.
- `Evaluate`/`SetVariable`: via the expression evaluator, writing through `IMemoryWriter`.
- `Source`: the C files from the `.dbj` paths; they normally exist on disk, so frames carry `Path`.
- Errors: a `BRK` or a crash in C code should stop with the C line it happened on.
- Bytecode: at launch, any function with an empty `lines` list (and a `source` that isn't the Oscar64 library) is bytecode. Write one warning to the Debug Console naming them and suggesting `-n` or `__native`. Breakpoints in them come back unverified with that reason; step over and out run through them; step into treats them like code without line info. The stack shows them as "bytecode" frames when the interpreter's return address is found (`mixed.c` covers this).
- `CustomRequest("live")` for a live view of globals and the current function, like BASIC's.

### Phase 3: tests

DAP tests started (`tests/BitMagic.X16Oscar64.DapTests`, run with `./daptests.sh`): X16D `--headless`, the test programs from the TestData tool (shared through `tests/TestPrograms.targets`), 9 tests covering breakpoints with the stack and locals, recursion with each frame's values, step over, into and out (through recursion), stop on entry, watches with paging and `SetVariable`, conditions, log points with the program's end, and bytecode. On a failed wait they save the screen to a PNG in the temp folder.

- Unit tests (Phase 1).
- Emulator tests: run the Phase 0 programs on the BitMagic emulator directly (copy `RomMachine` from BitMagic.X16Basic's ROM tests), stop at line addresses, and check the decoder reads the right values.
- DAP tests: copy `DapClient` from BitMagic.X16Basic (it already passes `--headless` and supports `debugMode` by assembly or package). Breakpoints, each kind of step, the stack with recursion, variables of every type, watches, `SetVariable`, and stepping into assembler.
- These need Oscar64 to have produced the test programs: reuse the TestData tool's output (`tests/programs/out`), run before the tests as the unit tests do. CI needs the ROM step from BitMagic.X16Basic's workflow (`X16_ROM_DIR` from the official emulator release) for the snapshots; Oscar64 downloads itself.

### Phase 4: the VSCode extension (`vscode/`)

**Done** (2026-11-27), from BitMagic.X16Basic's extension. `bitmagic-x16oscar64`, depends on `yazwh0.bitmagic`.
- `oscar64` debug type: `program` (a .c to compile, or a .prg with its .dbj), `compile`, `compilerArgs`, `outputFolder` (default `build` next to the program), `project`, `stopOnEntry`, `run`, `onProgramEnd`, `renderOnStop`, `romFile`, `sourceFolder`. It compiles with `-tm=x16 -g -n -O0` (an `-O` in the arguments replaces `-O0`), writes the X16D project into the extension's storage and starts a `bmasm` configuration marked `x16oscar64: true`. F5 on a C file with no launch.json works, and open C files are offered in the Run and Debug picker.
- Oscar64: `bitMagicX16Oscar64.compilerPath`, else `oscar64` on the PATH, else it offers to download the pinned release (v1.32.273) into its global storage (Windows; unpacked with `tar`). Messages (`file(line, col) : error N: text`) go in the Problems view; there's also an `oscar64` problem matcher for tasks.
- Commands: Debug / Run C File on the X16 (editor title run buttons for .c, setting `showRunButtons`), Compile C File with Oscar64, Show the X16 Screen, Create X16 Oscar64 Project (main.c and launch.json; `samples/hello` is one).
- The X16 Screen tab (display and typing) and the X16 Oscar64 Live view (where it is, globals, the line highlighted while it runs).
- Breakpoints allowed in `c` and `cpp` files.
- Tests: `npm test` (15, node's test runner: launch config, compiler arguments and messages, project building, template); and the DAP test `ExtensionTests` runs the extension's own `buildProject` (from `vscode/out/launch.js`) for the sample and debugs it in headless X16D.
- `npm run dev` (F5's pre-launch task) builds the debug mode with MSBuild, copies it into `debugmode/` and compiles; `npx @vscode/vsce package` gives a 150KB .vsix.

Not tried yet in a real VS Code window (it would pop up): F5 from `vscode/` opens `samples/hello`.

Original notes:

- An `oscar64` debug type: `program` (the `.c` file or the `.prg`), `compile` (run Oscar64 first: `-tm=x16 -n -g -O0` plus any extra arguments; needs a setting for the compiler's path), `project` (a BitMagic `project.json` to take the ROM, SD card and so on from), `stopOnEntry`.
- It writes an X16D project with `debugMode` set to the bundled mode and starts the `bmasm` debug type, exactly as `vscode/src/launch.ts` in BitMagic.X16Basic does. It loads the PRG with `directRun` or puts it on the SD card with `autobootRun` (decide in Phase 0 which works best for Oscar64's startup code).
- Reuse from BitMagic.X16Basic: the X16 Screen tab (`screen.ts`, `keys.ts`), the BitMagic early activation, and the copy scripts for the bundled debug mode.
- Problems from the compiler shown in the Problems view (parse Oscar64's error format).
- Settings: the Oscar64 path, extra compiler arguments, open the screen tab.

### Phase 5: packaging and release

**Done here** (2026-11-27):
- NuGet packages `BitMagic.X16Oscar64` and `BitMagic.X16Oscar64.Debugger` (the latter depends only on the former; BitMagic.X16Debugger is `PrivateAssets`). Both build against the BitMagic NuGet packages (0.1.92) as well as a checkout. The DAP test `TheDebugModeLoadsFromItsNuGetPackage` has X16D load the mode by `package` from `artifacts/packages` into a throwaway cache (`daptests.sh` packs first).
- `.github/workflows/workflow.yml`, from BitMagic.X16Basic's: Windows runner, the official emulator's ROM (r48) for the snapshots, unit tests (Oscar64 downloads itself), pack, the extension (compile, test, package), and on a `v*` tag publishing to NuGet (trusted publishing, `NUGET_USER`), the Marketplace (`vsce publish --oidc`) and Open VSX (`ovsx publish --trusted-publishing`).
- The icon: BitMagic's butterfly with "Oscar64", made by `vscode/scripts/make-icon.ps1` (System.Drawing), in the packages and the extension.
- Documentation pages in `docs/Oscar64` (landing, Debugging, Settings) to the docs' `STYLE.md`, with what to copy where in `docs/README.md`. Not put into `BitMagic/BitMagic.Documentation`: that checkout is on another branch with uncommitted work.

**Left for the user**: create the GitHub repo; trusted publishing policies on nuget.org, the Marketplace and Open VSX naming this repo and `workflow.yml`; the `NUGET_USER` secret; move the docs into BitMagic.Documentation; try the extension in a real VSCode window (F5 in `vscode/`).

Original notes:

- Same shape as BitMagic.X16Basic: `Directory.Build.props` with `UseLocalBitMagic`, NuGet packages for the library and debug mode, `workflow.yml` with trusted publishing.
- New GitHub repo (the user creates it), new trusted publishing policies on nuget.org, the Marketplace and Open VSX for this repo and its workflow file, the `NUGET_USER` secret, an icon (BitMagic's butterfly with "Oscar64" on it, as the BASIC one has "BASIC").
- A documentation page set in `BitMagic\BitMagic.Documentation` (follow its `STYLE.md`), like the BASIC section.

## Decisions to make along the way

- **Line breakpoints: every line, or on demand?** Setting a system breakpoint on every line start makes stepping simple and X16D's fast path keeps it quick, but a tight C loop will pay for it. The alternative is breakpoints only where the user has them, plus temporary ones for stepping (the next line's addresses, the return address for over and out). Measure in Phase 2: the BASIC mode's equivalent costs about 10% with the fast path.
- **Frame base for outer frames.** Depends on Phase 0: whether Oscar64 saves the caller's stack or frame pointer somewhere findable per frame.
- **How the extension compiles.** Run Oscar64 itself (needs the compiler's path), or debug a `.prg` and `.dbj` the user builds with their own tooling. Probably both.
- **Repo and package names.** `BitMagic.X16Oscar64` for the repo, with `BitMagic.X16Oscar64` (library), `BitMagic.X16Oscar64.Debugger` (debug mode) and an extension called "BitMagic X16 Oscar64" (`bitmagic-x16oscar64`), unless the user prefers otherwise.

## Risks

- The `.dbj` is lightly documented and may change between Oscar64 releases; pin a version in the tests and handle unknown fields.
- Promoted variables are invisible in optimised builds; the debugger should say a function was optimised rather than show a partial list without comment.
- Stepping through optimised code (inlining, code motion) will be jumpy; document `-O0` for debugging.
- Bytecode functions aren't supported; they're detected (empty `lines`), warned about at launch, and run through on step over.

## Working with the user

- UK English, concise, no em or en dashes in prose.
- Commits are the user's: short, plain, informal UK English, no co-author, session or credit lines. Never commit or push without being asked; use a branch and a PR rather than pushing to `main`.
- In BitMagic itself, any change goes in the relevant submodule on a branch with a PR, then the superproject pointer on `develop`.
