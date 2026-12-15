# Plan: several programs in one Oscar64 session

Debug several C programs in one session, each built and put on the SD card, and follow whichever one is loaded, as BitMagic does for `.bmasm` projects with several `files`.

Status: phase 1 (X16D) done on the BitMagic.X16Debugger branch `debug-mode-loads`, not yet committed: `IX16DebugModeLoads.OnFileLoad(DebugModeFileLoad)`, called from the LOAD hook, with `KernalFileState.LoadTarget` working out the address and length. Checked end to end with a probe in the Oscar64 mode (MENU.PRG and GAME.PRG both arrive at $0801 with the right lengths). Next: phase 2.

## How .bmasm does it

- The project lists its programs in `files`, eg `{ "type": "bitmagic", "filename": "game.bmasm", "outputFilename": "GAME.PRG" }`. Each is built and written to the SD card as its `outputFilename`.
- X16D hooks the kernal's `SETNAM` ($FFBD) and `LOAD` ($FFD5) (`X16Debug.cs`, `KernalFileState`). `SETNAM` resolves the name against the X16's current directory (`X16DirectoryTracker`) and reads the header; `LOAD` works out the load address (from X/Y or the header, by secondary address).
- On a `LOAD`, `DebugableFileManager.GetFileOnSdCard` finds the built file for that path, and `DebugWrapper.FileLoaded` maps its source map at the address, unverifies breakpoints in the memory being overwritten, arms the file's own, and X16D sends `BreakpointEvent`s.
- An unknown file clears the breakpoints in the range it loads over. Breakpoints in files not loaded yet stay unverified.

Oscar64 gets the same model, but the debug mode owns the C debug information, so X16D tells the mode about loads.

## 1. X16D: tell the debug mode about loads (BitMagic.X16Debugger PR)

- A new optional interface, `IX16DebugModeLoads`, with `OnFileLoaded(string sdCardPath, int debuggerAddress, int length, bool hasHeader)`, called from X16D's existing `LOAD` hook for every file, known or not. Called on the emulator thread while stopped, like `OnSystemBreakpoint`.
- No API version bump: X16D's check is exact (`ApiVersion != Version` is refused), so a bump would break the BASIC, Prog8 and other modes until each was rebuilt. A mode built with the interface still loads in an older X16D; it just never hears about loads.
- Tests in BitMagic: a `LOAD` reaches the mode with the path, address and bank, including one from a program's own code, and one into banked RAM.

## 2. Debug mode: a set of programs, one loaded

- Settings: `programs`, a list of `{ "filename": "src/game.c", "outputFilename": "GAME.PRG", "compilerArgs": [] }` (the same names as `.bmasm`'s `files`). The extension passes each one's `.prg` and `.dbj`. `source` stays as the short form for one program.
- State: a `DebugInfo` per program, and which one (or none) is loaded. A load overlapping a program's memory unloads it.
- `OnFileLoaded`:
  - a known program becomes the loaded one: the system breakpoints are rebuilt from it (main entry and return, user breakpoints, steps), and `BreakpointEvent`s verify its breakpoints and unverify the outgoing program's;
  - anything else overlapping the loaded program unloads it, so a stray load can't cause false stops.
- Stale build check: at `main` entry, compare memory with the loaded program's `.prg`, and warn in the Debug Console (not stopping at its breakpoints) if they differ.
- The return out of `main` only counts for the loaded program. All programs return through the same startup code, so this fixes the false "The program has finished." the tests found.
- Breakpoints in any program's source are accepted, and verified only while their program is loaded. A `.c` file in two programs maps into each.
- The stack, variables, watches, live view and BRK use the loaded program's `DebugInfo`; with none loaded, frames are assembly.
- `run: true` loads and runs the first program (or the one `run` names); the mode writes that one itself, so it calls its own load handling.
- With an older X16D (no load events), fall back to today's behaviour, the first program only, and say so once.

## 3. Extension

- `programs` in `oscar64.bitmagic.json`: the schema, the settings page (a list editor, like BitMagic's `files`), the schema generator.
- F5 builds every program, with errors in Problems, and stops if any fails. Compile C File builds the program the file is in.
- Each `.prg` goes on the SD card as its `outputFilename`, always fresh; no hand-written `sdCardFiles`.
- `run`: `true` for the first program, or a name, eg `"run": "MENU.PRG"`.
- Hovers use the file's program; the live view shows the loaded one.

## 4. Tests

- Unit: settings, finding a program by its SD card path (any case), breakpoints per program, a source in two programs.
- DAP, with `tests/programs/menu.c` and `game.c` (see `LoadingTests`):
  - a `game.c` breakpoint is unverified at the start;
  - `LOAD"GAME.PRG"` verifies it, and `RUN` stops there with game's locals and stack;
  - `LOAD"MENU.PRG"` afterwards unverifies it and verifies menu's;
  - an unlisted file loaded over the program causes no stops and no false "finished";
  - a stale `.prg` gets the warning;
  - a program loaded from C code, not typed, is detected.
- `AnotherProgramLoadedAtThePromptIsNotDebugged` becomes the multi-program test.

## 5. Docs and release

- A "Several programs" section on the Debugging page, `programs` on the Settings page, the READMEs.
- BitMagic first, then the debug mode and extension; the extension says when X16D is too old.

Not yet: two programs' code in memory at once (overlays in banked RAM). The load event carries the bank, so this can grow into it.
