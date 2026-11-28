using BitMagic.X16Oscar64.Memory;

namespace BitMagic.X16Oscar64.Code;

/// <summary>
/// What a native function's prologue does to Oscar64's software stack, read from the code since the
/// .dbj doesn't say. Needed to find the stack and frame pointers of callers in the call stack.
/// </summary>
/// <param name="FrameSize">how far the prologue moves the stack pointer (<c>$43</c>) down; the caller's is this much higher</param>
/// <param name="SetsFramePointer">whether the prologue sets the frame pointer (<c>$45</c>)</param>
/// <param name="SavedFramePointerOffset">where the caller's frame pointer is saved, relative to this function's frame pointer</param>
public sealed record Prologue(int FrameSize, bool SetsFramePointer, int SavedFramePointerOffset)
{
    public static Prologue None { get; } = new(0, false, 0);

    /// <summary>
    /// Reads the prologue from <paramref name="start"/> to <paramref name="end"/> (the function's first
    /// line). Recognises Oscar64's patterns:
    /// <code>
    /// SEC; LDA SP; SBC #lo; STA SP; (LDA SP+1; SBC #hi; STA SP+1 | BCS +2; DEC SP+1)
    /// LDY #n; LDA FP; STA (SP),y; INY; LDA FP+1; STA (SP),y          save the caller's FP
    /// CLC; LDA SP; ADC #k; STA FP; LDA SP+1; ADC #0; STA FP+1         FP = SP + k
    /// </code>
    /// </summary>
    public static Prologue Read(IMemoryReader code, int start, int end, int stackPointer = ZeroPage.Stack, int framePointer = ZeroPage.Locals)
    {
        if (end <= start)
            return None;

        var size = 0;                // total moved down so far
        var setsFp = false;
        int? fpFromSp = null;        // FP = SP + this, with SP as it was when FP was set
        var sizeAtFp = 0;
        int? savedAt = null;         // caller's FP saved at SP + this
        var sizeAtSave = 0;

        int loaded = -1;             // zero page address last loaded into A
        int adjust = 0;              // immediate last added (+) or subtracted (-) from A
        int y = -1;

        foreach (var i in Instruction.Walk(code, start, Math.Min(end, start + 256)))
        {
            switch (i.Opcode)
            {
                case Instruction.LdaZp:
                    loaded = i.ZeroPage;
                    adjust = 0;
                    break;

                case Instruction.SbcImm:
                    adjust = -i.Immediate;
                    break;

                case Instruction.AdcImm:
                    adjust = i.Immediate;
                    break;

                case Instruction.LdyImm:
                    y = i.Immediate;
                    break;

                case 0xc8: // INY
                    if (y >= 0) y++;
                    break;

                case 0x88: // DEY
                    if (y >= 0) y--;
                    break;

                case Instruction.StaZp:
                    if (i.ZeroPage == stackPointer && loaded == stackPointer && adjust < 0)
                        size += -adjust;
                    else if (i.ZeroPage == stackPointer + 1 && loaded == stackPointer + 1 && adjust < 0)
                        size += -adjust * 256;
                    else if (i.ZeroPage == framePointer && loaded == stackPointer)
                    {
                        setsFp = true;
                        fpFromSp = adjust;
                        sizeAtFp = size;
                    }
                    break;

                case Instruction.StaIndY:
                    if (i.ZeroPage == stackPointer && loaded == framePointer && y >= 0 && savedAt is null)
                    {
                        savedAt = y;
                        sizeAtSave = size;
                    }
                    break;

                default:
                    if (WritesA(i.Opcode))
                        loaded = -1;
                    break;
            }
        }

        var savedOffset = 0;
        if (setsFp && savedAt is int s && fpFromSp is int k)
        {
            // both are relative to SP at the time; convert to relative to FP
            // saved address = entry - sizeAtSave + s, FP = entry - sizeAtFp + k
            savedOffset = (s - sizeAtSave) - (k - sizeAtFp);
        }

        return new Prologue(size, setsFp, savedOffset);
    }

    // the other loads into A, the logic ops on it, transfers and PLA
    private static bool WritesA(byte opcode)
    {
        var column = opcode & 0x0f;
        var row = opcode >> 4;
        if (row is 0xa or 0xb && column is 0x1 or 0x2 or 0x5 or 0x9 or 0xd)
            return true; // LDA
        if (row <= 0x5 && column is 0x1 or 0x2 or 0x5 or 0x9 or 0xd)
            return true; // ORA, AND, EOR
        return opcode is 0x0a or 0x2a or 0x4a or 0x6a or 0x1a or 0x3a or 0x8a or 0x98 or 0x68;
    }
}

/// <summary>Oscar64's zero page registers on the X16 target. The .dbj gives a variable's base itself; these are for reading code.</summary>
public static class ZeroPage
{
    public const int FastCallParameters = 0x2d;
    /// <summary>The end (exclusive) of the zero page fastcall parameters; any more go in <c>sstack</c>.</summary>
    public const int FastCallParametersEnd = 0x39;
    public const int InstructionPointer = 0x39;
    public const int Accumulator = 0x3b;
    public const int Stack = 0x43;
    public const int Locals = 0x45;
}
