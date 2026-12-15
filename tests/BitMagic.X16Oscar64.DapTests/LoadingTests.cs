using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;

namespace BitMagic.X16Oscar64.DapTests;

/// <summary>
/// Programs loaded and run at the X16's prompt rather than by the debugger (run: false): menu and game are both
/// on the SD card, and the session is for menu.
/// </summary>
[TestClass]
public sealed class LoadingTests
{
    private static string Source(string file) => Path.Combine(Path.GetDirectoryName(DapClient.TypesSource)!, file);
    private static string Prg(string name) => Path.Combine(DapClient.Programs, "out", name + ".prg");

    private static int LineOf(string text, string file)
    {
        var lines = File.ReadAllLines(Source(file));
        var index = Array.FindIndex(lines, l => l.Contains(text));
        Assert.IsGreaterThanOrEqualTo(0, index, $"'{text}' isn't in {file}");
        return index + 1;
    }

    private static DapClient StartWithBoth()
    {
        var dap = DapClient.Start();
        dap.Launch("menu",
            settings: new JObject { ["run"] = false, ["stopOnEntry"] = true },
            project: new JObject
            {
                ["sdCardFiles"] = new JArray(new JObject { ["source"] = Prg("menu") }, new JObject { ["source"] = Prg("game") }),
            });
        System.Threading.Thread.Sleep(4000); // BASIC boots to READY
        return dap;
    }

    private static void LoadAndRun(DapClient dap, string file)
    {
        dap.Type($"LOAD\"{file}\"\n");
        System.Threading.Thread.Sleep(2000);
        dap.Type("RUN\n");
    }

    [TestMethod]
    public void TheProgramLoadedAtThePromptIsDetected()
    {
        using var dap = StartWithBoth();
        LoadAndRun(dap, "MENU.PRG");

        var stop = dap.WaitForStop();
        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, stop.Reason, dap.OutputText);
        var top = dap.StackTrace()[0];
        Assert.AreEqual("main", top.Name);
        StringAssert.EndsWith(top.Source.Path.Replace('\\', '/'), "/menu.c");
    }

    /// <summary>
    /// Today a session knows one program: another one loaded at the prompt runs, but isn't debugged. (Its main
    /// returns through the same startup code at the same address, so the session does say a program finished.)
    /// </summary>
    [TestMethod]
    public void AnotherProgramLoadedAtThePromptIsNotDebugged()
    {
        using var dap = StartWithBoth();
        LoadAndRun(dap, "MENU.PRG");
        Assert.AreEqual(StoppedEvent.ReasonValue.Entry, dap.WaitForStop().Reason, dap.OutputText);
        dap.Continue();
        Assert.IsTrue(dap.WaitForOutput("The program has finished."), dap.OutputText);

        var breakpoint = dap.SetBreakpoints(Source("game.c"), LineOf("score = add(score, i);", "game.c")).Breakpoints.Single();
        Assert.IsFalse(breakpoint.Verified);
        StringAssert.Contains(breakpoint.Message, "isn't part of the program being debugged");

        LoadAndRun(dap, "GAME.PRG");
        Assert.IsNull(dap.TryWaitForStop(10), "game.c's breakpoint shouldn't stop it");
        Assert.IsTrue(dap.WaitForOutput("LOAD called with '/GAME.PRG'"), dap.OutputText);
    }
}
