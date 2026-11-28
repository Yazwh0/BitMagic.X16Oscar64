using BitMagic.X16Oscar64.Dbj;

namespace BitMagic.X16Oscar64.Types;

/// <summary>The types from a .dbj, by typeid, with lookups by name for casts.</summary>
public sealed class TypeTable
{
    private readonly Dictionary<int, CType> _byId = new();
    private readonly Dictionary<string, CType> _byName = new();
    private readonly Dictionary<string, (CType Type, long Value)> _enumConstants = new();

    public TypeTable(IEnumerable<DbjType> types)
    {
        var list = types.ToList();

        foreach (var t in list)
            _byId[t.TypeId] = new CType(t.TypeId, t.Name ?? "", t.Size, KindOf(t), null);

        foreach (var t in list)
        {
            var type = _byId[t.TypeId];
            if (t.Eid is int eid)
                type.Element = Get(eid);

            if (type.Kind == TypeKind.Struct && t.Members is not null)
                type.Members = t.Members
                    .Where(m => m.TypeId is not null)
                    .Select(m => new CMember(m.Name, m.Offset ?? 0, Get(m.TypeId!.Value)))
                    .ToList();

            if (type.Kind == TypeKind.Enum && t.Members is not null)
                type.EnumMembers = t.Members
                    .Select(m => new CEnumMember(m.Name, m.Value ?? 0))
                    .OrderBy(m => m.Value)
                    .ToList();
        }

        // the .dbj repeats a named type at each use; prefer the copy with the most detail
        foreach (var type in _byId.Values.Where(t => t.Name.Length > 0 && t.Kind is TypeKind.Struct or TypeKind.Enum or TypeKind.Opaque))
        {
            if (!_byName.TryGetValue(type.Name, out var existing) || Detail(type) > Detail(existing))
                _byName[type.Name] = type;
        }

        foreach (var type in _byId.Values.Where(t => t.Kind == TypeKind.Enum))
            foreach (var m in type.EnumMembers)
                _enumConstants.TryAdd(m.Name, (type, m.Value));
    }

    private static int Detail(CType t) => t.Members.Count + t.EnumMembers.Count;

    private static TypeKind KindOf(DbjType t) => t.Type switch
    {
        "int" => TypeKind.Int,
        "uint" => TypeKind.UInt,
        "float" => TypeKind.Float,
        "bool" => TypeKind.Bool,
        "enum" => TypeKind.Enum,
        "ptr" => TypeKind.Pointer,
        "ref" => TypeKind.Reference,
        "rref" => TypeKind.RValueReference,
        "array" => TypeKind.Array,
        "struct" => TypeKind.Struct,
        _ => t.Size == 0 ? TypeKind.Void : TypeKind.Opaque,
    };

    /// <summary>The type with this typeid, or an opaque placeholder if the .dbj doesn't have it.</summary>
    public CType Get(int id) =>
        _byId.TryGetValue(id, out var t) ? t : _byId[id] = new CType(id, "", 0, TypeKind.Void);

    public IEnumerable<CType> All => _byId.Values;

    /// <summary>A struct, enum or other named type, by its name (without <c>struct</c>/<c>enum</c>).</summary>
    public CType? Named(string name) => _byName.GetValueOrDefault(name);

    /// <summary>An enum member as a constant, eg <c>BLUE</c>.</summary>
    public bool TryGetEnumConstant(string name, out CType type, out long value)
    {
        if (_enumConstants.TryGetValue(name, out var c))
        {
            (type, value) = c;
            return true;
        }
        type = CType.Void;
        value = 0;
        return false;
    }
}
