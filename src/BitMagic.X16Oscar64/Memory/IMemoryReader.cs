namespace BitMagic.X16Oscar64.Memory;

/// <summary>The 64K the CPU sees.</summary>
public interface IMemoryReader
{
    byte ReadByte(int address);
}

public interface IMemoryWriter : IMemoryReader
{
    void WriteByte(int address, byte value);
}

public static class MemoryExtensions
{
    public static int ReadWord(this IMemoryReader memory, int address) =>
        memory.ReadByte(address & 0xffff) | (memory.ReadByte((address + 1) & 0xffff) << 8);

    public static byte[] ReadBytes(this IMemoryReader memory, int address, int count)
    {
        var data = new byte[count];
        for (var i = 0; i < count; i++)
            data[i] = memory.ReadByte((address + i) & 0xffff);
        return data;
    }

    public static void WriteBytes(this IMemoryWriter memory, int address, ReadOnlySpan<byte> data)
    {
        for (var i = 0; i < data.Length; i++)
            memory.WriteByte((address + i) & 0xffff, data[i]);
    }
}

/// <summary>A 64K image in an array: a snapshot, or a loaded PRG for looking at the code.</summary>
public sealed class ArrayMemory : IMemoryWriter
{
    public byte[] Data { get; }

    /// <param name="data">the image, used as is if it's 64K, otherwise copied into the start of one</param>
    public ArrayMemory(byte[]? data = null)
    {
        if (data is { Length: >= 0x10000 })
        {
            Data = data;
            return;
        }

        Data = new byte[0x10000];
        data?.CopyTo(Data, 0);
    }

    public byte ReadByte(int address) => Data[address & 0xffff];
    public void WriteByte(int address, byte value) => Data[address & 0xffff] = value;

    /// <summary>A .prg file (load address then data) placed in an otherwise empty 64K.</summary>
    public static ArrayMemory FromPrg(byte[] prg)
    {
        var memory = new ArrayMemory();
        if (prg.Length > 2)
        {
            var load = prg[0] | (prg[1] << 8);
            var length = Math.Min(prg.Length - 2, 0x10000 - load);
            prg.AsSpan(2, length).CopyTo(memory.Data.AsSpan(load));
        }
        return memory;
    }
}
