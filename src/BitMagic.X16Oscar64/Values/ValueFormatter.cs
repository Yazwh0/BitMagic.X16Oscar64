using System.Globalization;
using System.Text;
using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Types;

namespace BitMagic.X16Oscar64.Values;

public sealed record ValueChild(string Name, CValue Value);

/// <summary>Turns values into display text and children, the way a debugger's variables view shows them.</summary>
public static class ValueFormatter
{
    private const int PreviewLength = 80;
    private const int StringLength = 64;

    public static string Format(CValue value, IMemoryReader memory, bool hex = false) =>
        Format(value, memory, hex, depth: 0);

    private static string Format(CValue value, IMemoryReader memory, bool hex, int depth)
    {
        var type = value.Type;
        switch (type.Kind)
        {
            case TypeKind.Int:
            case TypeKind.UInt:
                return FormatInteger(value, memory, hex);

            case TypeKind.Bool:
                return value.IsTrue(memory) ? "true" : "false";

            case TypeKind.Float:
                return FormatFloat(value.AsDouble(memory));

            case TypeKind.Enum:
            {
                var v = value.AsInteger(memory) & Mask(type.Size);
                var member = type.EnumMembers.FirstOrDefault(m => (m.Value & Mask(type.Size)) == v);
                return member is not null ? member.Name : hex ? Hex(v, type.Size) : v.ToString(CultureInfo.InvariantCulture);
            }

            case TypeKind.Pointer:
            case TypeKind.Reference:
            case TypeKind.RValueReference:
                return FormatPointer(value, memory);

            case TypeKind.Array:
                return depth > 0 && !IsString(type) ? "{...}" : FormatArray(value, memory, hex, depth);

            case TypeKind.Struct:
                return depth > 0 ? "{...}" : FormatStruct(value, memory, hex, depth);

            case TypeKind.Void:
                return "void";

            default:
                var bytes = value.Bytes(memory);
                var shown = string.Join(" ", bytes.Take(16).Select(b => b.ToString("X2")));
                return $"[{shown}{(bytes.Length > 16 ? " ..." : "")}]";
        }
    }

    private static string FormatInteger(CValue value, IMemoryReader memory, bool hex)
    {
        var type = value.Type;
        var v = value.AsInteger(memory);
        var text = hex ? Hex(v, type.Size) : type.IsSigned ? v.ToString(CultureInfo.InvariantCulture) : (v & Mask(type.Size)).ToString(CultureInfo.InvariantCulture);

        if (type.IsCharLike && (v & 0xff) is >= 0x20 and < 0x7f)
            text += $" '{(char)(v & 0xff)}'";
        return text;
    }

    public static string FormatFloat(double v) =>
        double.IsNaN(v) ? "NaN" :
        double.IsPositiveInfinity(v) ? "inf" :
        double.IsNegativeInfinity(v) ? "-inf" :
        ((float)v).ToString("G7", CultureInfo.InvariantCulture);

    private static string FormatPointer(CValue value, IMemoryReader memory)
    {
        var address = (int)(value.AsInteger(memory) & 0xffff);
        if (address == 0)
            return "NULL";

        var text = $"0x{address:X4}";
        if (value.Type.Element is { IsCharLike: true })
            text += " " + ReadString(memory, address, StringLength);
        return text;
    }

    private static bool IsString(CType type) => type.Kind == TypeKind.Array && type.Element is { IsCharLike: true };

    private static string FormatArray(CValue value, IMemoryReader memory, bool hex, int depth)
    {
        var type = value.Type;
        if (IsString(type))
        {
            var bytes = value.Bytes(memory);
            return Quote(bytes.TakeWhile(b => b != 0).Take(StringLength).ToArray(), truncated: bytes.TakeWhile(b => b != 0).Count() > StringLength);
        }

        var sb = new StringBuilder("{");
        for (var i = 0; i < type.Length; i++)
        {
            var part = Format(Element(value, i), memory, hex, depth + 1);
            if (sb.Length + part.Length > PreviewLength)
            {
                sb.Append("...");
                break;
            }
            if (i > 0) sb.Append(", ");
            sb.Append(part);
        }
        return sb.Append('}').ToString();
    }

    private static string FormatStruct(CValue value, IMemoryReader memory, bool hex, int depth)
    {
        var sb = new StringBuilder("{");
        var first = true;
        foreach (var m in value.Type.Members)
        {
            var part = $"{m.Name}={Format(value.Part(m.Type, m.Offset), memory, hex, depth + 1)}";
            if (sb.Length + part.Length > PreviewLength)
            {
                sb.Append(first ? "..." : ", ...");
                break;
            }
            if (!first) sb.Append(", ");
            sb.Append(part);
            first = false;
        }
        return sb.Append('}').ToString();
    }

    /// <summary>A NUL terminated string at an address, quoted, with non-printing bytes escaped.</summary>
    public static string ReadString(IMemoryReader memory, int address, int max)
    {
        var bytes = new List<byte>();
        for (var i = 0; i < max; i++)
        {
            var b = memory.ReadByte((address + i) & 0xffff);
            if (b == 0)
                return Quote(bytes.ToArray(), truncated: false);
            bytes.Add(b);
        }
        return Quote(bytes.ToArray(), truncated: true);
    }

    private static string Quote(byte[] bytes, bool truncated)
    {
        var sb = new StringBuilder("\"");
        foreach (var b in bytes)
        {
            sb.Append(b switch
            {
                (byte)'"' => "\\\"",
                (byte)'\\' => "\\\\",
                (byte)'\n' => "\\n",
                (byte)'\r' => "\\r",
                (byte)'\t' => "\\t",
                >= 0x20 and < 0x7f => ((char)b).ToString(),
                _ => $"\\x{b:x2}",
            });
        }
        sb.Append('"');
        if (truncated)
            sb.Append("...");
        return sb.ToString();
    }

    private static long Mask(int size) => size >= 8 ? -1L : (1L << (size * 8)) - 1;

    private static string Hex(long v, int size) => "0x" + (v & Mask(size)).ToString("X" + Math.Max(2, size * 2), CultureInfo.InvariantCulture);

    // ---- children

    /// <summary>Whether the value expands: structs, arrays, and pointers to something with a size.</summary>
    public static bool HasChildren(CValue value) => value.Type.Kind switch
    {
        TypeKind.Struct => value.Type.Members.Count > 0,
        TypeKind.Array => value.Type.Length > 0,
        TypeKind.Pointer or TypeKind.Reference or TypeKind.RValueReference => value.Type.Element is { Size: > 0 },
        _ => false,
    };

    /// <summary>How many children <see cref="Children"/> would give: array elements are paged, so this can be large.</summary>
    public static int ChildCount(CValue value) => value.Type.Kind switch
    {
        TypeKind.Struct => value.Type.Members.Count,
        TypeKind.Array => value.Type.Length,
        _ => HasChildren(value) ? PointerChildren(value.Type) : 0,
    };

    private static int PointerChildren(CType pointer) =>
        pointer.Element is { Kind: TypeKind.Struct } s ? s.Members.Count : 1;

    /// <summary>
    /// The children: struct members, array elements (from <paramref name="start"/>, for paging), or
    /// for a pointer the members of the struct it points at, or the one value it points at (<c>*</c>).
    /// A null pointer has none.
    /// </summary>
    public static IReadOnlyList<ValueChild> Children(CValue value, IMemoryReader memory, int start = 0, int count = int.MaxValue)
    {
        var type = value.Type;
        switch (type.Kind)
        {
            case TypeKind.Struct:
                return type.Members.Skip(start).Take(count).Select(m => new ValueChild(m.Name, value.Part(m.Type, m.Offset))).ToList();

            case TypeKind.Array:
            {
                var end = (int)Math.Min((long)start + count, type.Length);
                var list = new List<ValueChild>();
                for (var i = Math.Max(0, start); i < end; i++)
                    list.Add(new ValueChild($"[{i}]", Element(value, i)));
                return list;
            }

            case TypeKind.Pointer:
            case TypeKind.Reference:
            case TypeKind.RValueReference:
            {
                if (type.Element is not { Size: > 0 } element)
                    return [];
                var address = (int)(value.AsInteger(memory) & 0xffff);
                if (address == 0)
                    return [];
                var target = CValue.At(element, address);
                if (element.Kind == TypeKind.Struct)
                    return Children(target, memory, start, count);
                return start == 0 && count > 0 ? [new ValueChild("*", target)] : [];
            }

            default:
                return [];
        }
    }

    public static CValue Element(CValue array, int index) =>
        array.Part(array.Type.Element!, index * array.Type.Element!.Size);
}
