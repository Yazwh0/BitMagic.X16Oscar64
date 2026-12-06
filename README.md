# BitMagic.X16Oscar64

Source-level debugging in VS Code for C programs compiled with [Oscar64](https://github.com/drmortalwombat/oscar64) for the Commander X16, as a debug mode for [BitMagic](https://bitmagic.org)'s debugger (X16D) and a VS Code extension.

- `src/BitMagic.X16Oscar64`: reads Oscar64's `.dbj` debug information (checked against the program's code), lines, scopes, the call stack, values and a C expression evaluator. No BitMagic dependency.
- `src/BitMagic.X16Oscar64.Debugger`: the debug mode X16D loads.
- `vscode/`: the extension (see its README).
- `tools/BitMagic.X16Oscar64.SchemaGenerator`: writes `vscode/oscar64Project.schema.json`, the schema for `oscar64.bitmagic.json`, from BitMagic's project schema (in `../BitMagic`) and `OscarSettings`. Run it with `dotnet run --project tools/BitMagic.X16Oscar64.SchemaGenerator` after changing either; a unit test fails while it's out of date.
- `tests/`: unit tests, DAP tests against a headless X16D (`./daptests.sh`), and the tool that compiles the test programs and takes memory snapshots on the emulator before they run.

See `plan.md` for how it works and what's left.
