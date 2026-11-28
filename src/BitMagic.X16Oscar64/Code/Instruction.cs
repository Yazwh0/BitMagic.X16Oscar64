using BitMagic.X16Oscar64.Memory;

namespace BitMagic.X16Oscar64.Code;

/// <summary>One decoded 65C02 instruction: enough to walk code and read operands, not a disassembler.</summary>
public readonly record struct Instruction(int Address, byte Opcode, int Length, int Operand)
{
    public int Next => Address + Length;

    /// <summary>The zero page address this instruction reads or writes, or -1.</summary>
    public int ZeroPage => Length >= 2 && UsesZeroPage(Opcode) ? Operand & 0xff : -1;

    /// <summary>The immediate operand (eg <c>LDA #$06</c>), or -1.</summary>
    public int Immediate => Length == 2 && IsImmediate(Opcode) ? Operand & 0xff : -1;

    public static Instruction Decode(IMemoryReader memory, int address)
    {
        var opcode = memory.ReadByte(address);
        var length = LengthOf(opcode);
        var operand = length switch
        {
            2 => memory.ReadByte(address + 1),
            3 => memory.ReadWord(address + 1),
            _ => 0,
        };
        return new Instruction(address, opcode, length, operand);
    }

    /// <summary>Decodes from <paramref name="start"/> up to (not including) <paramref name="end"/>.</summary>
    public static IEnumerable<Instruction> Walk(IMemoryReader memory, int start, int end)
    {
        var address = start;
        while (address < end)
        {
            var i = Decode(memory, address);
            yield return i;
            address = i.Next;
        }
    }

    /// <summary>The length of a WDC 65C02 instruction. BRK counts as one byte.</summary>
    public static int LengthOf(byte opcode)
    {
        var column = opcode & 0x0f;
        var row = opcode >> 4;
        return column switch
        {
            0x0 => opcode switch
            {
                0x00 or 0x40 or 0x60 => 1, // BRK, RTI, RTS
                0x20 => 3,                 // JSR
                _ => 2,                    // branches, LDY#, CPY#, CPX#
            },
            0x1 or 0x2 or 0x4 or 0x5 or 0x6 or 0x7 => 2,
            0x3 or 0x8 or 0xa or 0xb => 1,
            0x9 => (row & 1) == 0 ? 2 : 3, // even rows #imm, odd rows abs,y
            _ => 3,                         // abs, abs,x, JMP, BBR/BBS
        };
    }

    private static bool IsImmediate(byte opcode) => opcode switch
    {
        0x09 or 0x29 or 0x49 or 0x69 or 0x89 or 0xa9 or 0xc9 or 0xe9 => true,
        0xa0 or 0xa2 or 0xc0 or 0xe0 => true,
        0x02 or 0x22 or 0x42 or 0x62 or 0x82 or 0xc2 or 0xe2 => true, // 65C02 two byte NOPs
        _ => false,
    };

    private static bool UsesZeroPage(byte opcode)
    {
        var column = opcode & 0x0f;
        return column switch
        {
            0x1 or 0x4 or 0x5 or 0x6 or 0x7 or 0xf => true, // (zp,x) (zp),y zp zp,x RMB/SMB BBR/BBS
            0x2 => !IsImmediate(opcode),                    // (zp)
            _ => false,
        };
    }

    public const byte Jsr = 0x20;
    public const byte LdaZp = 0xa5;
    public const byte StaZp = 0x85;
    public const byte SbcImm = 0xe9;
    public const byte AdcImm = 0x69;
    public const byte DecZp = 0xc6;
    public const byte LdyImm = 0xa0;
    public const byte StaIndY = 0x91;
}
