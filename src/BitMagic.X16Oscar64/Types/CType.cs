using System.Collections.Concurrent;

namespace BitMagic.X16Oscar64.Types;

public enum TypeKind
{
    /// <summary>Something the .dbj doesn't describe beyond its size, eg a union. Shown as bytes.</summary>
    Opaque,
    Void,
    Int,
    UInt,
    Float,
    Bool,
    Enum,
    Pointer,
    Reference,
    RValueReference,
    Array,
    Struct,
}

public sealed record CMember(string Name, int Offset, CType Type);

public sealed record CEnumMember(string Name, long Value);

/// <summary>
/// A C type from the .dbj, or one of the built in types used for literals and casts. Oscar64's
/// <c>int</c> is 16 bits, <c>long</c> 32, and <c>char</c> is unsigned.
/// </summary>
public sealed class CType
{
    /// <summary>The .dbj typeid, or negative for the built in types.</summary>
    public int Id { get; }
    /// <summary>The name the .dbj gives (struct, enum or typedef name), or empty.</summary>
    public string Name { get; }
    public int Size { get; }
    public TypeKind Kind { get; }
    /// <summary>The pointed to or element type, for pointers, references and arrays.</summary>
    public CType? Element { get; internal set; }
    public IReadOnlyList<CMember> Members { get; internal set; } = [];
    public IReadOnlyList<CEnumMember> EnumMembers { get; internal set; } = [];

    internal CType(int id, string name, int size, TypeKind kind, CType? element = null)
    {
        Id = id;
        Name = name;
        Size = size;
        Kind = kind;
        Element = element;
    }

    public bool IsInteger => Kind is TypeKind.Int or TypeKind.UInt or TypeKind.Bool or TypeKind.Enum;
    public bool IsArithmetic => IsInteger || Kind == TypeKind.Float;
    public bool IsPointer => Kind is TypeKind.Pointer or TypeKind.Reference or TypeKind.RValueReference;
    /// <summary>Signed for arithmetic: int, and enums (which Oscar64 stores in a byte when they fit, but promotes to int).</summary>
    public bool IsSigned => Kind == TypeKind.Int;
    /// <summary>The number of elements, for an array whose element size is known.</summary>
    public int Length => Kind == TypeKind.Array && Element is { Size: > 0 } e ? Size / e.Size : 0;
    public bool IsCharLike => Kind is TypeKind.Int or TypeKind.UInt && Size == 1;

    public CMember? Member(string name) => Members.FirstOrDefault(m => m.Name == name);

    /// <summary>The type as C would write it, eg <c>unsigned int</c>, <c>struct Point*</c>, <c>int[10]</c>.</summary>
    public string DisplayName => Kind switch
    {
        TypeKind.Pointer => Element is null ? "void*" : PointerName(Element) + "*",
        TypeKind.Reference => Element is null ? "void&" : PointerName(Element) + "&",
        TypeKind.RValueReference => Element is null ? "void&&" : PointerName(Element) + "&&",
        TypeKind.Array => ArrayName(),
        _ => BaseName,
    };

    private static string PointerName(CType t) => t.Kind == TypeKind.Array ? $"({t.DisplayName})" : t.DisplayName;

    private string ArrayName()
    {
        // int[2][3]: the innermost element type, then each dimension outermost first
        var dims = new List<int>();
        var t = this;
        while (t.Kind == TypeKind.Array && t.Element is not null)
        {
            dims.Add(t.Length);
            t = t.Element;
        }
        return t.DisplayName + string.Concat(dims.Select(d => $"[{d}]"));
    }

    private string BaseName
    {
        get
        {
            switch (Kind)
            {
                case TypeKind.Struct:
                    return Name.Length > 0 ? "struct " + Name : "struct";
                case TypeKind.Enum:
                    return Name.Length > 0 ? "enum " + Name : "enum";
            }

            if (Name.Length > 0)
                return Name;

            return (Kind, Size) switch
            {
                (TypeKind.Int, 1) => "signed char",
                (TypeKind.Int, 2) => "int",
                (TypeKind.Int, 4) => "long",
                (TypeKind.UInt, 1) => "char",
                (TypeKind.UInt, 2) => "unsigned int",
                (TypeKind.UInt, 4) => "unsigned long",
                (TypeKind.Float, _) => "float",
                (TypeKind.Bool, _) => "bool",
                (TypeKind.Void, _) => "void",
                (TypeKind.Opaque, _) => $"?[{Size}]",
                _ => $"{Kind.ToString().ToLowerInvariant()}{Size * 8}",
            };
        }
    }

    public override string ToString() => DisplayName;

    // ---- built in types, for literals, casts and arithmetic results

    public static CType Void { get; } = new(-1, "", 0, TypeKind.Void);
    public static CType Char { get; } = new(-2, "", 1, TypeKind.UInt);
    public static CType SignedChar { get; } = new(-3, "", 1, TypeKind.Int);
    public static CType Int { get; } = new(-4, "", 2, TypeKind.Int);
    public static CType UnsignedInt { get; } = new(-5, "", 2, TypeKind.UInt);
    public static CType Long { get; } = new(-6, "", 4, TypeKind.Int);
    public static CType UnsignedLong { get; } = new(-7, "", 4, TypeKind.UInt);
    public static CType Float { get; } = new(-8, "", 4, TypeKind.Float);
    public static CType Bool { get; } = new(-9, "", 1, TypeKind.Bool);

    /// <summary>The built in integer type of a size and signedness.</summary>
    public static CType Integer(int size, bool signed) => (size, signed) switch
    {
        (1, true) => SignedChar,
        (1, false) => Char,
        (2, true) => Int,
        (2, false) => UnsignedInt,
        (4, true) => Long,
        _ => UnsignedLong,
    };

    private static readonly ConcurrentDictionary<CType, CType> Pointers = new(ReferenceEqualityComparer.Instance);

    /// <summary>A pointer to <paramref name="element"/>, for <c>&amp;x</c> and casts. Made up, as the .dbj only has the pointer types the program uses.</summary>
    public static CType PointerTo(CType element) =>
        Pointers.GetOrAdd(element, e => new CType(-100, "", 2, TypeKind.Pointer, e));
}
