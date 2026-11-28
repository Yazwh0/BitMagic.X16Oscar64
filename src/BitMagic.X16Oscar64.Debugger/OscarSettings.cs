using Newtonsoft.Json;

namespace BitMagic.X16Oscar64.Debugger;

/// <summary>The <c>settings</c> of the project's <c>debugMode</c>, or what the VS Code extension sends.</summary>
public sealed class OscarSettings
{
    /// <summary>The .prg built by Oscar64 with <c>-g</c>. Relative to the project's base path.</summary>
    [JsonProperty("program")]
    public string? Program { get; set; }

    /// <summary>The debug information; the .dbj next to <see cref="Program"/> if left out.</summary>
    [JsonProperty("dbj")]
    public string? Dbj { get; set; }

    /// <summary>
    /// Load the program at BASIC's READY and RUN it (the default). If false the program is left for
    /// you (or the project) to load, and is debugged once it runs.
    /// </summary>
    [JsonProperty("run")]
    public bool Run { get; set; } = true;

    /// <summary>Stop on <c>main</c>'s first line.</summary>
    [JsonProperty("stopOnEntry")]
    public bool StopOnEntry { get; set; }

    /// <summary>
    /// <c>ready</c> (the default): when <c>main</c> returns, carry on at BASIC's READY.
    /// <c>terminate</c>: end the debug session.
    /// </summary>
    [JsonProperty("onProgramEnd")]
    public string OnProgramEnd { get; set; } = "ready";

    /// <summary>Draw the whole screen when stopping, so output shows straight away rather than when the beam next gets to it.</summary>
    [JsonProperty("renderOnStop")]
    public bool RenderOnStop { get; set; } = true;

    /// <summary>
    /// Where to look for sources whose path in the .dbj doesn't exist here (eg built on another
    /// machine): by file name, in this folder. Relative to the project's base path.
    /// </summary>
    [JsonProperty("sourceFolder")]
    public string? SourceFolder { get; set; }

    internal bool TerminateAtEnd => string.Equals(OnProgramEnd, "terminate", StringComparison.OrdinalIgnoreCase);
}
