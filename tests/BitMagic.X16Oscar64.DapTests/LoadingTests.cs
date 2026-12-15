using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;

namespace BitMagic.X16Oscar64.DapTests;

/// <summary>
/// Programs loaded and run at the X16's prompt rather than by the debugger (run: false), with menu and game on
/// the SD card: debugged as several programs, or with just menu.
/// </summary>
[TestClass]
public sealed class LoadingTests
{
    private const string Finished = "The program has finished.";

    private static string Source(string file) => Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, file);
    private static string Prg(string name) => Path.Combine(DapClient.Programs, "out", name + ".prg");

    private static int LineOf(string text, string file)
    {
        var lines = File.ReadAllLines(Source(file));
        var index = Array.FindIndex(lines, l => l.Contains(text));
        Assert.IsGreaterThanOrEqualTo(0, index, $"'{text}' isn't in {file}");
        return index + 1;
    }

    private static JObject OnTheSdCard(params string[] files) =>
        new() { ["sdCardFiles"] = new JArray(files.Select(f => new JObject { ["source"] = f })) };

    private static JObject Program(string name) =>
        new() { ["program"] = Prg(name), ["outputFilename"] = name.ToUpperInvariant() + ".PRG" };

    /// <summary>A session for menu and game, both on the SD card, waiting at READY.</summary>
    private static DapClient StartWithBoth()
    {
        var dap = DapClient.Start();
        dap.Launch("menu",
            settings: new JObject { ["run"] = false, ["stopOnEntry"] = true, ["programs"] = new JArray(Program("menu"), Program("game")) },
            project: OnTheSdCard(Prg("menu"), Prg("game")));
        System.Threading.Thread.Sleep(4000); // BASIC boots to READY
        return dap;
    }

    /// <summary>A session for menu alone, with these files on the SD card, waiting at READY.</summary>
    private static DapClient StartWithMenu(params string[] sdCardFiles)
    {
        var dap = DapClient.Start();
        dap.Launch("menu", settings: new JObject { ["run"] = false, ["stopOnEntry"] = true }, project: OnTheSdCard(sdCardFiles));
        System.Threading.Thread.Sleep(4000);
        return dap;
    }

    private static void Load(DapClient dap, string file)
    {
        dap.Type($"LOAD\"{file}\"\n");
        System.Threading.Thread.Sleep(2000);
    }

    private static void LoadAndRun(DapClient dap, string file)
    {
        Load(dap, file);
        dap.Type("RUN\n");
    }

    private static void AssertStoppedIn(DapClient dap, string function, string file)
    {
        var top = dap.StackTrace()[0];
        Assert.AreEqual(function, top.Name, dap.OutputText);
        StringAssert.EndsWith(top.Source.Path.Replace('\\', '/'), "/" + file);
    }

    private static bool SpinUntil(Func<bool> condition, int seconds = 30)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < until)
        {
            if (condition())
                return true;
            System.Threading.Thread.Sleep(100);
        }
        return false;
    }

    [TestMethod]
    public void TheProgramLoadedAtThePromptIsDetected()
    {
        using var dap = StartWithBoth();
        LoadAndRun(dap, "MENU.PRG");

        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, dap.WaitForStop().Reason, dap.OutputText);
        AssertStoppedIn(dap, "main", "menu.c");
    }

    [TestMethod]
    public void EachProgramIsDebuggedWhenItsLoaded()
    {
        using var dap = StartWithBoth();
        var gameLine = LineOf("score = add(score, i);", "game.c");

        // nothing's loaded yet, so game.c's breakpoint waits for it
        var breakpoint = dap.SetBreakpoints(Source("game.c"), gameLine).Breakpoints.Single();
        Assert.IsFalse(breakpoint.Verified);
        Assert.AreEqual("Set when GAME.PRG is loaded.", breakpoint.Message);

        LoadAndRun(dap, "MENU.PRG");
        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, dap.WaitForStop().Reason, dap.OutputText);
        AssertStoppedIn(dap, "main", "menu.c");
        dap.Continue();
        Assert.IsTrue(dap.WaitForOutput(Finished), dap.OutputText);

        Load(dap, "GAME.PRG");
        Assert.IsNotNull(dap.WaitForBreakpointChange(breakpoint.Id!.Value, b => b.Verified), "loading GAME.PRG sets its breakpoint" + Environment.NewLine + dap.OutputText);

        dap.Type("RUN\n");
        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, dap.WaitForStop().Reason, dap.OutputText);
        AssertStoppedIn(dap, "main", "game.c");

        dap.Continue();
        Assert.AreEqual(StoppedEvent.ReasonValue.Breakpoint, dap.WaitForStop().Reason, dap.OutputText);
        AssertStoppedIn(dap, "play", "game.c");
        Assert.AreEqual("0", dap.ScopeVariables("Locals")["i"].Value);

        // let game finish: its end is game's, the second program to finish
        dap.SetBreakpoints(Source("game.c"), Array.Empty<int>());
        dap.Continue();
        Assert.IsTrue(SpinUntil(() => dap.OutputCount(Finished) == 2), dap.OutputText);

        // game is still the one in memory until menu is loaded over it
        var again = dap.SetBreakpoints(Source("game.c"), gameLine).Breakpoints.Single();
        Assert.IsTrue(again.Verified, "game is still loaded");
        Load(dap, "MENU.PRG");
        Assert.IsNotNull(dap.WaitForBreakpointChange(again.Id!.Value, b => !b.Verified), "loading MENU.PRG unsets game's breakpoint");
    }

    /// <summary>
    /// With only menu debugged, a program loaded over it isn't debugged, and its end isn't taken for menu's (every
    /// program goes back through the same startup code).
    /// </summary>
    [TestMethod]
    public void AnotherProgramLoadedOverTheOneDebuggedIsNotDebugged()
    {
        using var dap = StartWithMenu(Prg("menu"), Prg("game"));
        LoadAndRun(dap, "MENU.PRG");
        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, dap.WaitForStop().Reason, dap.OutputText);
        dap.Continue();
        Assert.IsTrue(dap.WaitForOutput(Finished), dap.OutputText);

        var breakpoint = dap.SetBreakpoints(Source("game.c"), LineOf("score = add(score, i);", "game.c")).Breakpoints.Single();
        Assert.IsFalse(breakpoint.Verified);
        Assert.AreEqual("This file isn't part of the program being debugged.", breakpoint.Message);

        LoadAndRun(dap, "GAME.PRG");
        Assert.IsTrue(dap.WaitForOutput("/GAME.PRG was loaded over 'menu.prg', so it isn't debugged now."), dap.OutputText);
        Assert.IsNull(dap.TryWaitForStop(5), "nothing in game stops it");
        Assert.AreEqual(1, dap.OutputCount(Finished), "game ending isn't menu ending" + Environment.NewLine + dap.OutputText);
    }

    /// <summary>
    /// The sample of several programs (samples/menu-and-game): the menu is run, and loads and runs the game from its
    /// own code, through a loader in golden RAM. Nothing is typed; the game is debugged as soon as it's loaded.
    /// </summary>
    [TestMethod]
    public void TheSamplesMenuLoadsTheGameItself()
    {
        var sample = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, "..", "..", "samples", "menu-and-game"));
        var game = Path.Combine(sample, "game.c");

        // on the SD card with their names there, as the extension's sdCardCopy does
        var folder = Path.Combine(Path.GetTempPath(), "BitMagic.X16Oscar64.DapTests", "sample-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.Copy(Prg("sample_menu"), Path.Combine(folder, "MENU.PRG"));
        File.Copy(Prg("sample_game"), Path.Combine(folder, "GAME.PRG"));

        using var dap = DapClient.Start();
        var programs = new JArray(
            new JObject { ["program"] = Prg("sample_menu"), ["outputFilename"] = "MENU.PRG" },
            new JObject { ["program"] = Prg("sample_game"), ["outputFilename"] = "GAME.PRG" });
        dap.Launch("sample_menu",
            settings: new JObject { ["programs"] = programs, ["onProgramEnd"] = "terminate" },
            project: OnTheSdCard(Path.Combine(folder, "MENU.PRG"), Path.Combine(folder, "GAME.PRG")));

        var line = Array.FindIndex(File.ReadAllLines(game), l => l.Contains("score += points(level, round);")) + 1;
        var breakpoint = dap.SetBreakpoints(game, line).Breakpoints.Single();
        Assert.IsFalse(breakpoint.Verified, "the menu's running, not the game");

        Assert.AreEqual(StoppedEvent.ReasonValue.Breakpoint, dap.WaitForStop().Reason, dap.OutputText);
        AssertStoppedIn(dap, "play", "game.c");
        Assert.AreEqual("4", dap.Evaluate("level"), "the level the menu chose, passed through golden RAM");
        Assert.AreEqual("0", dap.Evaluate("round"));
        StringAssert.Contains(dap.OutputText, "/GAME.PRG loaded, debugging 'sample_game.prg'.");

        // the game's end is the session's
        dap.SetBreakpoints(game, Array.Empty<int>());
        dap.Continue();
        Assert.IsTrue(dap.WaitForTerminate(), dap.OutputText);
    }

    /// <summary>A MENU.PRG on the SD card that isn't the build being debugged is said so, and not debugged.</summary>
    [TestMethod]
    public void AnOldBuildIsntDebugged()
    {
        // game's bytes, called MENU.PRG
        var folder = Path.Combine(Path.GetTempPath(), "BitMagic.X16Oscar64.DapTests", "old-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var old = Path.Combine(folder, "MENU.PRG");
        File.Copy(Prg("game"), old);

        using var dap = StartWithMenu(old);
        LoadAndRun(dap, "MENU.PRG");

        Assert.IsTrue(dap.WaitForOutput("/MENU.PRG on the SD card isn't the 'menu.prg' being debugged"), dap.OutputText);
        Assert.IsNull(dap.TryWaitForStop(5), "it doesn't stop on entry in code that isn't menu's");
    }
}
