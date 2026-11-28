using BitMagic.X16Oscar64.Code;
using BitMagic.X16Oscar64.Memory;

namespace BitMagic.X16Oscar64;

/// <summary>One frame of the call stack.</summary>
/// <param name="Pc">where it is: the current instruction for the top frame, the JSR for callers</param>
/// <param name="Function">the C function, or null in code with no function (runtime routines, assembler)</param>
/// <param name="Line">the line it's on, or null outside a line (prologue, code without lines)</param>
/// <param name="Context">the pointer values to find its stack locals with</param>
/// <param name="CpuStackPointer">the CPU stack pointer (low byte) at this frame</param>
public sealed record StackFrame(int Pc, FunctionInfo? Function, LineRange? Line, FrameContext Context, int CpuStackPointer)
{
    /// <summary>A function with line information, so source level.</summary>
    public bool IsSource => Function is { IsBytecode: false } && Line is not null;
}

/// <summary>
/// Walks the CPU stack for JSR return addresses. A candidate counts only if the byte before it is a
/// JSR whose target is the function the walk is in, so stale words on the stack are skipped. Each
/// step out of a function undoes its prologue to give the caller's stack and frame pointers.
/// </summary>
public static class CallStack
{
    public static IReadOnlyList<StackFrame> Walk(DebugInfo info, IMemoryReader memory, int pc, int cpuStackPointer, int maxFrames = 64)
    {
        var frames = new List<StackFrame>();
        var sp = memory.ReadWord(ZeroPage.Stack);
        var fp = memory.ReadWord(ZeroPage.Locals);

        var function = info.FunctionAt(pc);
        frames.Add(Frame(info, pc, function, sp, fp, memory, cpuStackPointer & 0xff));

        // the top frame's prologue may not have run yet
        var prologueDone = function is null || pc >= function.FirstLineAddress;

        var s = (cpuStackPointer & 0xff) + 1;
        while (s < 0xff && frames.Count < maxFrames)
        {
            var returnAddress = memory.ReadWord(0x100 + s) + 1;
            var jsr = returnAddress - 3;
            if (IsCallInto(info, memory, jsr, function, pc))
            {
                if (function is not null && prologueDone)
                {
                    var prologue = function.Prologue;
                    if (prologue.SetsFramePointer)
                        fp = memory.ReadWord(fp + prologue.SavedFramePointerOffset);
                    sp = (sp + prologue.FrameSize) & 0xffff;
                }

                pc = jsr;
                function = info.FunctionAt(jsr);
                prologueDone = true;
                s += 2;
                frames.Add(Frame(info, jsr, function, sp, fp, memory, s - 1));
                continue;
            }
            s++;
        }

        return frames;
    }

    private static StackFrame Frame(DebugInfo info, int pc, FunctionInfo? function, int sp, int fp, IMemoryReader memory, int cpuSp) =>
        new(pc, function, info.LineAt(pc), new FrameContext(new Dictionary<int, int> { [ZeroPage.Stack] = sp, [ZeroPage.Locals] = fp }, memory), cpuSp);

    /// <summary>Whether <paramref name="jsr"/> is a JSR that would have called the code at <paramref name="pc"/>.</summary>
    private static bool IsCallInto(DebugInfo info, IMemoryReader memory, int jsr, FunctionInfo? callee, int pc)
    {
        if (jsr < 0 || memory.ReadByte(jsr) != Instruction.Jsr)
            return false;

        // the call has to come from known code
        if (info.FunctionAt(jsr) is null && info.MemoryObjectAt(jsr) is not { Type: "NATIVE_CODE" })
            return false;

        var target = memory.ReadWord(jsr + 1);
        if (callee is not null)
            return target == callee.Start || (target >= callee.Start && target < callee.FirstLineAddress);

        // in the ROM (eg the KERNAL's CHROUT under printf): any call into the ROM
        if (pc >= 0xc000)
            return target >= 0xc000;

        // in code without a function: the target is in the same memory object, or just before
        var here = info.MemoryObjectAt(pc);
        if (here is not null && target >= here.Start && target < here.End)
            return true;
        return target <= pc && pc - target < 0x200;
    }
}
