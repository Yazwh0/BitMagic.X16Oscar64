using System.Buffers.Binary;
using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Types;

namespace BitMagic.X16Oscar64.Values;

/// <summary>
/// A typed value: either in memory at an address (an lvalue, which can be assigned to and have its
/// address taken) or computed (an rvalue, held as its bytes). Multi-byte values are little endian;
/// floats are IEEE-754 single precision.
/// </summary>
public sealed class CValue
{
    public CType Type { get; }
    /// <summary>Where it is in memory, for an lvalue.</summary>
    public int? Address { get; }
    private readonly byte[]? _bytes;

    private CValue(CType type, int? address, byte[]? bytes)
    {
        Type = type;
        Address = address;
        _bytes = bytes;
    }

    public static CValue At(CType type, int address) => new(type, address & 0xffff, null);
    public static CValue FromBytes(CType type, byte[] bytes) => new(type, null, bytes);

    public bool IsLValue => Address is not null;

    public byte[] Bytes(IMemoryReader memory) =>
        _bytes ?? memory.ReadBytes(Address!.Value, Math.Min(Type.Size, 0x10000));

    /// <summary>A part of this value: a struct member or array element.</summary>
    public CValue Part(CType type, int offset) =>
        Address is int a
            ? At(type, a + offset)
            : FromBytes(type, Slice(_bytes!, offset, type.Size));

    private static byte[] Slice(byte[] bytes, int offset, int size)
    {
        var result = new byte[size];
        if (offset < bytes.Length)
            bytes.AsSpan(offset, Math.Min(size, bytes.Length - offset)).CopyTo(result);
        return result;
    }

    // ---- reading as numbers

    /// <summary>An integer, pointer, bool or enum, sign extended if the type is signed.</summary>
    public long AsInteger(IMemoryReader memory)
    {
        if (Type.Kind == TypeKind.Float)
            return (long)AsDouble(memory);

        var bytes = Bytes(memory);
        var size = Math.Min(bytes.Length, 8);
        ulong v = 0;
        for (var i = size - 1; i >= 0; i--)
            v = (v << 8) | bytes[i];

        if (Type.IsSigned && size is > 0 and < 8 && (bytes[size - 1] & 0x80) != 0)
            v |= ulong.MaxValue << (size * 8);

        return (long)v;
    }

    public double AsDouble(IMemoryReader memory)
    {
        if (Type.Kind == TypeKind.Float)
        {
            var bytes = Bytes(memory);
            return bytes.Length >= 4 ? BinaryPrimitives.ReadSingleLittleEndian(bytes) : 0;
        }
        var v = AsInteger(memory);
        if (Type.IsSigned || Type.Size >= 8)
            return v;
        return (ulong)v & ((1UL << (Type.Size * 8)) - 1);
    }

    public bool IsTrue(IMemoryReader memory) =>
        Type.Kind == TypeKind.Float ? AsDouble(memory) != 0 : Bytes(memory).Any(b => b != 0);

    // ---- making values

    public static CValue Integer(CType type, long value)
    {
        var bytes = new byte[type.Size];
        for (var i = 0; i < bytes.Length; i++)
            bytes[i] = (byte)(value >> (i * 8));
        return FromBytes(type, bytes);
    }

    public static CValue Float(double value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(bytes, (float)value);
        return FromBytes(CType.Float, bytes);
    }

    /// <summary>A pointer to <paramref name="address"/>.</summary>
    public static CValue Pointer(CType pointerType, int address) => Integer(pointerType, address & 0xffff);

    public override string ToString() => Address is int a ? $"{Type} @ ${a:X4}" : $"{Type} = [{string.Join(" ", _bytes!.Select(b => b.ToString("X2")))}]";
}
