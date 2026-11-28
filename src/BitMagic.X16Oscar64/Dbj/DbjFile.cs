using System.Text.Json;
using System.Text.Json.Serialization;

namespace BitMagic.X16Oscar64.Dbj;

/// <summary>
/// The raw contents of an Oscar64 <c>.dbj</c> file (written with <c>-g</c>), as the compiler writes
/// it. See <c>Compiler::WriteDbjFile</c> and <c>Linker::WriteDbjFile</c> in Oscar64. Unknown fields
/// are ignored and missing ones left at their defaults, as the format changes between releases.
/// </summary>
public sealed class DbjFile
{
    public List<DbjMemory> Memory { get; set; } = [];
    public List<DbjVariable> Variables { get; set; } = [];
    public List<DbjFunction> Functions { get; set; } = [];
    public List<DbjType> Types { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public static DbjFile Load(string path) => Parse(File.ReadAllText(path));

    public static DbjFile Parse(string json)
    {
        // Oscar64 writes strings with printf("%s") and no escaping. C names can't hold a backslash
        // or a quote, so the only backslashes are Windows path separators, which would otherwise be
        // read as escapes (or fail to parse).
        json = json.Replace('\\', '/');
        return JsonSerializer.Deserialize<DbjFile>(json, Options) ?? new DbjFile();
    }
}

/// <summary>An object in the memory map. <see cref="End"/> is exclusive.</summary>
public sealed class DbjMemory
{
    public string Name { get; set; } = "";
    public string XName { get; set; } = "";
    public int Start { get; set; }
    public int End { get; set; }
    /// <summary>The linker section type, eg NATIVE_CODE, BYTE_CODE, DATA, BSS, STACK.</summary>
    public string Type { get; set; } = "";
    public string Source { get; set; } = "";
    public int Line { get; set; }
}

/// <summary>
/// A variable. Globals and statics have absolute addresses. In a function: fastcall parameters are
/// absolute zero page addresses; stack variables are offsets from the pointer at <see cref="Base"/>;
/// placed locals are absolute and have <see cref="Enter"/>/<see cref="Leave"/>. Parameters never have
/// Enter/Leave.
/// </summary>
public sealed class DbjVariable
{
    public string Name { get; set; } = "";
    public int Start { get; set; }
    public int End { get; set; }
    public int? Base { get; set; }
    public int? Enter { get; set; }
    public int? Leave { get; set; }
    public int TypeId { get; set; }
    public List<DbjReference> References { get; set; } = [];
}

public sealed class DbjReference
{
    public string Source { get; set; } = "";
    public int Line { get; set; }
    public int Column { get; set; }
}

public sealed class DbjFunction
{
    public string Name { get; set; } = "";
    public string XName { get; set; } = "";
    public int Start { get; set; }
    public int End { get; set; }
    public int TypeId { get; set; }
    public string Source { get; set; } = "";
    public int Line { get; set; }
    public List<DbjLine> Lines { get; set; } = [];
    public List<DbjLine> Origins { get; set; } = [];
    public List<DbjVariable> Variables { get; set; } = [];
    public List<DbjReference> References { get; set; } = [];
}

/// <summary>The code for (part of) a source line. <see cref="End"/> is exclusive.</summary>
public sealed class DbjLine
{
    public int Start { get; set; }
    public int End { get; set; }
    public string Source { get; set; } = "";
    public int Line { get; set; }
}

public sealed class DbjType
{
    public string Name { get; set; } = "";
    public int TypeId { get; set; }
    public int Size { get; set; }
    /// <summary>int, uint, float, bool, enum, ptr, ref, rref, array, struct; missing for anything else (unions, functions, void).</summary>
    public string? Type { get; set; }
    /// <summary>The element type, for ptr, ref, rref and array.</summary>
    public int? Eid { get; set; }
    public List<DbjMember>? Members { get; set; }
}

/// <summary>A struct member (with Offset and TypeId) or an enum member (with Value).</summary>
public sealed class DbjMember
{
    public string Name { get; set; } = "";
    public int? Offset { get; set; }
    public int? TypeId { get; set; }
    public long? Value { get; set; }
}
