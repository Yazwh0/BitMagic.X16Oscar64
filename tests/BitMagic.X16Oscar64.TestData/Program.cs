// Makes the unit tests' data in tests/programs: out/ (compiled programs) and snapshots/.
// Usage: BitMagic.X16Oscar64.TestData <tests/programs folder> [--rom <folder with rom.bin and basic.sym>]
// The ROM folder can also come from X16_ROM_DIR. Without a ROM the snapshots are skipped.
// Only what's missing or older than its inputs is made; out/.generated is written once everything is.
using BitMagic.X16Oscar64;
using BitMagic.X16Oscar64.TestData;

try
{
    if (args.Length < 1)
        throw new ToolException("Usage: BitMagic.X16Oscar64.TestData <tests/programs folder> [--rom <folder>]");

    var folder = Path.GetFullPath(args[0]);
    var romIndex = Array.IndexOf(args, "--rom");
    var rom = romIndex >= 0 && romIndex + 1 < args.Length ? args[romIndex + 1] : Environment.GetEnvironmentVariable("X16_ROM_DIR");

    var output = Path.Combine(folder, "out");
    var snapshots = Path.Combine(folder, "snapshots");
    Directory.CreateDirectory(output);
    Directory.CreateDirectory(snapshots);

    // ---- compile
    string? oscar64 = null;
    foreach (var build in TestPrograms.Builds)
    {
        var source = Path.Combine(folder, build.Source);
        var prg = Path.Combine(output, build.Name + ".prg");
        var dbj = Path.Combine(output, build.Name + ".dbj");
        if (UpToDate([prg, dbj], [source]))
            continue;

        oscar64 ??= Oscar64.Find();
        Console.WriteLine($"Compiling {build.Source} ({build.Options}) to {build.Name}");
        Oscar64.Compile(oscar64, folder, build);
    }

    // ---- snapshots
    if (string.IsNullOrWhiteSpace(rom) || !File.Exists(Path.Combine(rom, "rom.bin")) || !File.Exists(Path.Combine(rom, "basic.sym")))
    {
        Console.WriteLine($"warning: no ROM{(string.IsNullOrWhiteSpace(rom) ? "" : $" at '{rom}'")}, so no memory snapshots: the tests that use them will be inconclusive. Set X16_ROM_DIR to a folder with rom.bin and basic.sym.");
        return 0;
    }

    foreach (var spec in TestPrograms.Snapshots)
    {
        var prg = Path.Combine(output, spec.Program + ".prg");
        var dbj = Path.Combine(output, spec.Program + ".dbj");
        var path = Path.Combine(snapshots, spec.Name);
        if (UpToDate([path + ".bin", path + ".regs"], [prg, dbj]))
            continue;

        var info = DebugInfo.Load(dbj, prg);
        var sourceFile = Path.GetFullPath(Path.Combine(folder, TestPrograms.Builds.First(b => b.Name == spec.Program).Source));
        var source = info.ResolveSource(sourceFile) ?? throw new ToolException($"{sourceFile} isn't in {spec.Program}'s debug information.");
        var line = Array.FindIndex(File.ReadAllLines(sourceFile), l => l.Contains(spec.LineText)) + 1;
        if (line == 0)
            throw new ToolException($"'{spec.LineText}' isn't in {source}.");
        var ranges = info.RangesForLine(source, line);
        if (ranges.Count == 0)
            throw new ToolException($"Line {line} ('{spec.LineText}') has no code in {spec.Program}.");

        Console.WriteLine($"Snapshot {spec.Name}: {spec.Program} at line {line} (${ranges[0].Start:X4}), hit {spec.Hit}");
        Snapshots.Take(rom, File.ReadAllBytes(prg), ranges[0].Start, spec.Hit, path);
    }

    File.WriteAllText(Path.Combine(output, ".generated"), $"Oscar64 {TestPrograms.Oscar64Version}\n");
    return 0;
}
catch (ToolException e)
{
    Console.Error.WriteLine($"error: {e.Message}");
    return 1;
}

static bool UpToDate(string[] outputs, string[] inputs)
{
    if (!outputs.All(File.Exists))
        return false;
    var oldest = outputs.Min(File.GetLastWriteTimeUtc);
    return inputs.All(i => File.GetLastWriteTimeUtc(i) <= oldest);
}
