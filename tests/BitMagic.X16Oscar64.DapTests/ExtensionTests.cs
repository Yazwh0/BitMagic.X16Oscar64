using System.Diagnostics;
using Newtonsoft.Json.Linq;

namespace BitMagic.X16Oscar64.DapTests;

/// <summary>The VS Code extension's side: the project it writes for X16D, debugging its sample.</summary>
[TestClass]
public sealed class ExtensionTests
{
    private static string Repo => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, "..", ".."));

    [TestMethod]
    public void TheExtensionsProjectDebugsItsSample()
    {
        var launchJs = Path.Combine(Repo, "vscode", "out", "launch.js");
        if (!File.Exists(launchJs))
            Assert.Inconclusive($"No {launchJs}: compile the extension first (npm run compile in vscode).");

        var sample = Path.Combine(Repo, "samples", "hello", "main.c");
        var prg = Path.Combine(DapClient.Programs, "out", "hello.prg");
        var folder = Path.Combine(Path.GetTempPath(), "BitMagic.X16Oscar64.DapTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var projectFile = Path.Combine(folder, "project.json");

        // what the extension does in resolveDebugConfigurationWithSubstitutedVariables, with its own code
        var config = new JObject { ["program"] = sample, ["onProgramEnd"] = "terminate", ["romFile"] = Path.Combine(DapClient.RomDirectory, "rom.bin") };
        var script = $"const l = require({JsonString(launchJs)}); " +
                     $"const p = l.buildProject({config.ToString(Newtonsoft.Json.Formatting.None)}, {JsonString(prg)}, {JsonString(DapClient.DebugMode)}); " +
                     $"require('fs').writeFileSync({JsonString(projectFile)}, JSON.stringify(p, null, 4));";
        RunNode(script);

        using var dap = DapClient.Start();
        var line = Array.FindIndex(File.ReadAllLines(sample), l => l.Contains("total += points[i].y;")) + 1;
        dap.LaunchProject(projectFile, () => dap.SetBreakpoints(sample, line));

        dap.WaitForStop();
        Assert.AreEqual("main", dap.StackTrace()[0].Name);
        Assert.AreEqual("0", dap.Evaluate("i"));
        Assert.AreEqual("{x=0, y=0}", dap.Evaluate("points[0]"));

        dap.SetBreakpoints(sample, Array.Empty<int>());
        dap.Continue();
        Assert.IsTrue(dap.WaitForTerminate(), dap.OutputText);
    }

    [TestMethod]
    public void TheDebugModeLoadsFromItsNuGetPackage()
    {
        // the newest pack of the debug mode in artifacts/packages (dotnet pack, see the workflow)
        var package = Directory.Exists(DapClient.PackageFolder)
            ? Directory.GetFiles(DapClient.PackageFolder, "BitMagic.X16Oscar64.Debugger.*.nupkg").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
        if (package is null)
            Assert.Inconclusive($"No debug mode package in {DapClient.PackageFolder}: dotnet pack src/BitMagic.X16Oscar64 and src/BitMagic.X16Oscar64.Debugger first.");
        var version = Path.GetFileNameWithoutExtension(package)["BitMagic.X16Oscar64.Debugger.".Length..];

        using var dap = DapClient.Start();
        var debugMode = new JObject { ["package"] = "BitMagic.X16Oscar64.Debugger", ["version"] = version, ["source"] = DapClient.PackageFolder };
        dap.Launch(debugMode: debugMode, breakpointLines: [Array.FindIndex(File.ReadAllLines(DapClient.TypesSource), l => l.Contains("int r = v * v;")) + 1]);

        dap.WaitForStop();
        Assert.AreEqual("square", dap.StackTrace()[0].Name);
        Assert.IsTrue(Directory.EnumerateFiles(dap.PackageCache, "BitMagic.X16Oscar64.Debugger.dll", SearchOption.AllDirectories).Any(), "loaded from the package cache");
    }

    /// <summary>
    /// An oscar64.bitmagic.json with programs, through the extension's own code: each program goes on the SD card
    /// with its name there (game renamed and in a folder), and the one loaded is debugged.
    /// </summary>
    [TestMethod]
    public void TheExtensionsProjectOfSeveralProgramsPutsThemOnTheSdCard()
    {
        var outFolder = Path.Combine(Repo, "vscode", "out");
        if (!File.Exists(Path.Combine(outFolder, "launch.js")))
            Assert.Inconclusive($"No {outFolder}: compile the extension first (npm run compile in vscode).");

        var folder = Path.Combine(Path.GetTempPath(), "BitMagic.X16Oscar64.DapTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var menu = Path.Combine(DapClient.Programs, "out", "menu.prg");
        var game = Path.Combine(DapClient.Programs, "out", "game.prg");

        var oscarProject = Path.Combine(folder, "oscar64.bitmagic.json");
        File.WriteAllText(oscarProject, new JObject
        {
            ["debugMode"] = new JObject
            {
                ["package"] = "BitMagic.X16Oscar64.Debugger",
                ["settings"] = new JObject
                {
                    ["run"] = false,
                    ["programs"] = new JArray(
                        new JObject { ["program"] = menu },
                        new JObject { ["program"] = game, ["outputFilename"] = "GAMES/PLAY.PRG" }),
                },
            },
        }.ToString());

        // the extension's sdCardCopy: game.prg copied to the name it has on the card
        var play = Path.Combine(folder, "PLAY.PRG");
        File.Copy(game, play);

        // what the extension does in resolveDebugConfigurationWithSubstitutedVariables, with its own code
        var projectFile = Path.Combine(folder, "project.json");
        var launch = new JObject { ["romFile"] = Path.Combine(DapClient.RomDirectory, "rom.bin") };
        var script = $"const l = require({JsonString(Path.Combine(outFolder, "launch.js"))}); " +
                     $"const pf = require({JsonString(Path.Combine(outFolder, "projectFile.js"))}); " +
                     $"const project = pf.readProjectFile({JsonString(oscarProject)}); " +
                     $"const r = pf.resolveConfiguration({launch.ToString(Newtonsoft.Json.Formatting.None)}, project, {{ compilerArgs: [] }}, p => p); " +
                     $"const copies = {{ 'PLAY.PRG': {JsonString(play)} }}; " +
                     "const built = r.programs.map(p => ({ prg: p.prg, name: p.name, sdCardFile: copies[p.name.split('/').pop()] ?? p.prg })); " +
                     $"const x16 = l.buildProject(r, built, {JsonString(DapClient.DebugMode)}, project.project, project.folder); " +
                     $"require('fs').writeFileSync({JsonString(projectFile)}, JSON.stringify(x16, null, 4));";
        RunNode(script);

        using var dap = DapClient.Start();
        var gameSource = Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, "game.c");
        var line = Array.FindIndex(File.ReadAllLines(gameSource), l => l.Contains("score = add(score, i);")) + 1;
        dap.LaunchProject(projectFile, () => dap.SetBreakpoints(gameSource, line));
        System.Threading.Thread.Sleep(4000); // BASIC boots to READY

        dap.Type("LOAD\"//GAMES/:PLAY.PRG\"\n");
        System.Threading.Thread.Sleep(2000);
        dap.Type("RUN\n");

        dap.WaitForStop();
        var top = dap.StackTrace()[0];
        Assert.AreEqual("play", top.Name, dap.OutputText);
        StringAssert.EndsWith(top.Source.Path.Replace('\\', '/'), "/game.c");
        StringAssert.Contains(dap.OutputText, "/GAMES/PLAY.PRG loaded, debugging 'game.prg'.");
    }

    private static string JsonString(string s) => new JValue(s).ToString(Newtonsoft.Json.Formatting.None);

    private static void RunNode(string script)
    {
        var psi = new ProcessStartInfo("node") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(script);
        Process process;
        try
        {
            process = Process.Start(psi)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            Assert.Inconclusive("No node on the PATH.");
            return;
        }
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, error);
    }
}
