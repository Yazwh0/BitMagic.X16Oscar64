using BitMagic.X16Emulator;
using BitMagic.X16Oscar64.Memory;

namespace BitMagic.X16Oscar64.Debugger;

/// <summary>The 64K as the CPU sees it now: main RAM, the selected RAM bank at $A000 and the selected ROM bank at $C000.</summary>
internal sealed class EmulatorMemory(Emulator emulator) : IMemoryWriter
{
    public byte ReadByte(int address)
    {
        address &= 0xffff;
        return address switch
        {
            < 0xa000 => emulator.Memory[address],
            < 0xc000 => emulator.RamBank[emulator.Memory[0] * 0x2000 + address - 0xa000],
            _ => emulator.RomBank[(int)emulator.RomBankAct * 0x4000 + address - 0xc000],
        };
    }

    public void WriteByte(int address, byte value)
    {
        address &= 0xffff;
        if (address < 0xa000)
            emulator.Memory[address] = value;
        else if (address < 0xc000)
            emulator.RamBank[emulator.Memory[0] * 0x2000 + address - 0xa000] = value;
    }

    /// <summary>Into a given RAM bank, eg for BASIC's EXEC text.</summary>
    public void WriteBank(int bank, int address, ReadOnlySpan<byte> data) =>
        data.CopyTo(emulator.RamBank[(bank * 0x2000 + address - 0xa000)..]);
}
