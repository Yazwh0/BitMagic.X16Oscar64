using BitMagic.X16Oscar64.Values;
using Newtonsoft.Json.Linq;

namespace BitMagic.X16Oscar64.Debugger;

// The x16Mode request, for the extension's live view: where the program is and its globals, read straight
// from memory while it runs, so values can be a line out of step with each other.
public sealed partial class Oscar64DebugMode
{
    public JToken? CustomRequest(string command, JObject? arguments) => command switch
    {
        "live" => Live(arguments?.Value<int?>("maxVariables") ?? 200),
        _ => null,
    };

    private JObject Live(int maxVariables)
    {
        // nothing of ours in memory: nowhere to say it is, and no globals to show
        if (_active is not { } program)
            return new JObject { ["running"] = false, ["pc"] = _emulator.Pc, ["globals"] = new JArray() };

        var pc = _emulator.Pc;
        var function = _info.FunctionAt(pc);
        var line = _info.LineAt(pc);

        var result = new JObject
        {
            ["running"] = _programRunning,
            ["function"] = function?.Name ?? _info.MemoryObjectAt(pc)?.Name,
            ["pc"] = pc,
            ["program"] = program.Name,
        };

        // where it is in the program's own code (in the library or the ROM it's the nearest C caller worth showing)
        if (_programRunning && line is not null && IsUserSource(line.Source))
        {
            result["source"] = LocalPath(line.Source);
            result["sourceLine"] = line.Line;
        }

        var globals = new JArray();
        foreach (var g in _info.Globals.Where(g => g.Kind == VariableKind.Global && g.Source is not null && IsUserSource(g.Source))
                     .OrderBy(g => g.Name, StringComparer.Ordinal).Take(maxVariables))
        {
            if (g.Location is not AbsoluteLocation a)
                continue;
            string value;
            try
            {
                value = ValueFormatter.Format(CValue.At(g.Type, a.Address), _memory);
            }
            catch (Exception e)
            {
                value = $"<{e.Message}>";
            }
            globals.Add(new JObject { ["name"] = g.Name, ["value"] = value, ["type"] = g.Type.DisplayName });
        }
        result["globals"] = globals;
        return result;
    }
}
