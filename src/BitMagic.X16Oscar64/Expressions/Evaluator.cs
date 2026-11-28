using BitMagic.X16Oscar64.Memory;
using BitMagic.X16Oscar64.Types;
using BitMagic.X16Oscar64.Values;

namespace BitMagic.X16Oscar64.Expressions;

/// <summary>What an expression's names mean and where memory is.</summary>
public interface IEvaluationContext
{
    IMemoryReader Memory { get; }
    /// <summary>A variable or enum constant, or null if there's nothing by that name.</summary>
    CValue? Lookup(string name);
    /// <summary>A struct, enum or typedef name, for casts and sizeof.</summary>
    CType? NamedType(string name);
}

/// <summary>
/// Evaluates C expressions with C's rules at Oscar64's sizes: <c>int</c> is 16 bits, so
/// <c>char</c> and <c>bool</c> promote to a 16 bit int, and unsigned wins at equal size.
/// </summary>
public static class Evaluator
{
    public static CValue Evaluate(string text, IEvaluationContext context) =>
        Evaluate(Parser.Parse(text, context.NamedType), context);

    public static CValue Evaluate(Expr expr, IEvaluationContext context)
    {
        var m = context.Memory;
        switch (expr)
        {
            case LiteralExpr l:
                return l.Value;

            case NameExpr n:
                return context.Lookup(n.Name) ?? throw new EvaluationException($"'{n.Name}' isn't known here.");

            case MemberExpr member:
            {
                var target = Evaluate(member.Target, context);
                if (member.Arrow)
                {
                    if (!target.Type.IsPointer)
                        throw new EvaluationException($"'->' needs a pointer to a struct, not '{target.Type.DisplayName}'.");
                    target = Dereference(target, m, "->");
                }
                if (target.Type.Kind == TypeKind.Opaque)
                    throw new EvaluationException($"The debug information doesn't describe the members of '{target.Type.DisplayName}'.");
                if (target.Type.Kind != TypeKind.Struct)
                    throw new EvaluationException(member.Arrow
                        ? $"'->' needs a pointer to a struct, not '{target.Type.DisplayName}'."
                        : $"'.' needs a struct, not '{target.Type.DisplayName}'{(target.Type.IsPointer ? " (use '->')" : "")}.");
                var found = target.Type.Member(member.Member)
                    ?? throw new EvaluationException($"'{target.Type.DisplayName}' has no member '{member.Member}'.");
                return target.Part(found.Type, found.Offset);
            }

            case IndexExpr index:
            {
                var target = Evaluate(index.Target, context);
                var i = Evaluate(index.Index, context);
                if (!i.Type.IsInteger)
                    throw new EvaluationException("An index has to be an integer.");
                var n = i.AsInteger(m);
                if (target.Type.Kind == TypeKind.Array)
                    return target.Part(target.Type.Element!, (int)(n * target.Type.Element!.Size));
                if (target.Type.IsPointer)
                {
                    var element = PointedAt(target.Type, "[]");
                    return CValue.At(element, (int)(target.AsInteger(m) + n * element.Size));
                }
                throw new EvaluationException($"'[]' needs an array or pointer, not '{target.Type.DisplayName}'.");
            }

            case UnaryExpr u:
                return Unary(u.Op, Evaluate(u.Operand, context), m);

            case CastExpr c:
                return Convert(Decay(Evaluate(c.Operand, context)), c.Type, m);

            case SizeofTypeExpr s:
                return CValue.Integer(CType.UnsignedInt, s.Type.Size);

            case SizeofExpr s:
                return CValue.Integer(CType.UnsignedInt, Evaluate(s.Operand, context).Type.Size);

            case ConditionalExpr c:
                return Evaluate(c.Condition, context).IsTrue(m) ? Evaluate(c.IfTrue, context) : Evaluate(c.IfFalse, context);

            case BinaryExpr b:
                if (b.Op is "&&" or "||")
                {
                    var left = Evaluate(b.Left, context).IsTrue(m);
                    var result = b.Op == "&&" ? left && Evaluate(b.Right, context).IsTrue(m) : left || Evaluate(b.Right, context).IsTrue(m);
                    return Boolean(result);
                }
                return Binary(b.Op, Evaluate(b.Left, context), Evaluate(b.Right, context), m);

            default:
                throw new EvaluationException("Can't evaluate that.");
        }
    }

    // ---- assignment

    /// <summary>Writes <paramref name="value"/>, converted to the target's type, into the target.</summary>
    public static void Assign(CValue target, CValue value, IMemoryWriter memory)
    {
        if (target.Address is not int address)
            throw new EvaluationException("That can't be assigned to.");
        if (target.Type.Kind == TypeKind.Array)
            throw new EvaluationException("An array can't be assigned to as a whole.");
        var converted = Convert(Decay(value), target.Type, memory);
        memory.WriteBytes(address, converted.Bytes(memory));
    }

    // ---- conversions

    public static CValue Convert(CValue value, CType target, IMemoryReader m)
    {
        var source = value.Type;
        switch (target.Kind)
        {
            case TypeKind.Float:
                RequireScalar(source, target);
                return CValue.Float(value.AsDouble(m));

            case TypeKind.Bool:
                RequireScalar(source, target);
                return CValue.Integer(target, value.IsTrue(m) ? 1 : 0);

            case TypeKind.Int:
            case TypeKind.UInt:
            case TypeKind.Enum:
            case TypeKind.Pointer:
            case TypeKind.Reference:
            case TypeKind.RValueReference:
                RequireScalar(source, target);
                return CValue.Integer(target, source.Kind == TypeKind.Float ? (long)value.AsDouble(m) : value.AsInteger(m));

            case TypeKind.Void:
                return CValue.FromBytes(CType.Void, []);

            default:
                if (source.Id == target.Id || (source.Size == target.Size && source.DisplayName == target.DisplayName))
                    return value;
                throw new EvaluationException($"Can't convert '{source.DisplayName}' to '{target.DisplayName}'.");
        }
    }

    private static void RequireScalar(CType source, CType target)
    {
        if (!(source.IsArithmetic || source.IsPointer))
            throw new EvaluationException($"Can't convert '{source.DisplayName}' to '{target.DisplayName}'.");
    }

    /// <summary>An array used as a value is a pointer to its first element.</summary>
    private static CValue Decay(CValue value) =>
        value.Type.Kind == TypeKind.Array && value.Address is int a
            ? CValue.Pointer(CType.PointerTo(value.Type.Element!), a)
            : value;

    private static CType Promote(CType t) =>
        t.Kind is TypeKind.Bool or TypeKind.Enum || (t.IsInteger && t.Size < 2) ? CType.Int : t;

    /// <summary>The type two arithmetic operands are converted to.</summary>
    private static CType Common(CType a, CType b)
    {
        if (a.Kind == TypeKind.Float || b.Kind == TypeKind.Float)
            return CType.Float;
        a = Promote(a);
        b = Promote(b);
        if (a.Size == b.Size)
            return CType.Integer(a.Size, a.IsSigned && b.IsSigned);
        return a.Size > b.Size ? CType.Integer(a.Size, a.IsSigned) : CType.Integer(b.Size, b.IsSigned);
    }

    /// <summary>An integer value converted to <paramref name="type"/>'s size and signedness.</summary>
    private static long Fit(long v, CType type)
    {
        var bits = type.Size * 8;
        if (bits >= 64)
            return v;
        var mask = (1L << bits) - 1;
        v &= mask;
        if (type.IsSigned && (v & (1L << (bits - 1))) != 0)
            v |= ~mask;
        return v;
    }

    private static CValue Boolean(bool b) => CValue.Integer(CType.Int, b ? 1 : 0);

    // ---- operators

    private static CValue Unary(string op, CValue operand, IMemoryReader m)
    {
        switch (op)
        {
            case "*":
                return Dereference(operand, m, "*");

            case "&":
                if (operand.Address is not int address)
                    throw new EvaluationException("'&' needs something in memory.");
                return CValue.Pointer(CType.PointerTo(operand.Type), address);

            case "!":
                RequireScalar(Decay(operand).Type, CType.Bool);
                return Boolean(!Decay(operand).IsTrue(m));
        }

        var type = operand.Type;
        if (!type.IsArithmetic)
            throw new EvaluationException($"'{op}' needs a number, not '{type.DisplayName}'.");

        if (type.Kind == TypeKind.Float)
        {
            if (op == "~")
                throw new EvaluationException("'~' needs an integer.");
            var d = operand.AsDouble(m);
            return CValue.Float(op == "-" ? -d : d);
        }

        var t = Promote(type);
        var v = Fit(operand.AsInteger(m), t);
        return CValue.Integer(t, op switch
        {
            "-" => -v,
            "~" => ~v,
            _ => v,
        });
    }

    private static CValue Dereference(CValue value, IMemoryReader m, string op)
    {
        if (value.Type.Kind == TypeKind.Array)
            return value.Part(value.Type.Element!, 0);
        if (!value.Type.IsPointer)
            throw new EvaluationException($"'{op}' needs a pointer, not '{value.Type.DisplayName}'.");
        var element = PointedAt(value.Type, op);
        return CValue.At(element, (int)value.AsInteger(m));
    }

    private static CType PointedAt(CType pointer, string op) =>
        pointer.Element is { Kind: not TypeKind.Void } e
            ? e
            : throw new EvaluationException($"'{op}' can't be used on a '{pointer.DisplayName}'; cast it first.");

    private static CValue Binary(string op, CValue left, CValue right, IMemoryReader m)
    {
        left = Decay(left);
        right = Decay(right);
        var lp = left.Type.IsPointer;
        var rp = right.Type.IsPointer;

        if (lp || rp)
            return PointerBinary(op, left, right, m);

        if (!left.Type.IsArithmetic || !right.Type.IsArithmetic)
            throw new EvaluationException($"'{op}' can't be used with '{left.Type.DisplayName}' and '{right.Type.DisplayName}'.");

        if (op is "<<" or ">>")
        {
            if (left.Type.Kind == TypeKind.Float || right.Type.Kind == TypeKind.Float)
                throw new EvaluationException($"'{op}' needs integers.");
            var t = Promote(left.Type);
            var v = Fit(left.AsInteger(m), t);
            var by = (int)Math.Clamp(right.AsInteger(m), 0, 63);
            if (op == "<<")
                return CValue.Integer(t, v << by);
            return CValue.Integer(t, t.IsSigned ? v >> by : (long)((ulong)v >> by));
        }

        var type = Common(left.Type, right.Type);

        if (type.Kind == TypeKind.Float)
        {
            var a = left.AsDouble(m);
            var b = right.AsDouble(m);
            return op switch
            {
                "+" => CValue.Float(a + b),
                "-" => CValue.Float(a - b),
                "*" => CValue.Float(a * b),
                "/" => CValue.Float(a / b),
                "<" => Boolean(a < b),
                ">" => Boolean(a > b),
                "<=" => Boolean(a <= b),
                ">=" => Boolean(a >= b),
                "==" => Boolean(a == b),
                "!=" => Boolean(a != b),
                _ => throw new EvaluationException($"'{op}' needs integers."),
            };
        }

        var x = Fit(left.AsInteger(m), type);
        var y = Fit(right.AsInteger(m), type);
        if (op is "/" or "%" && y == 0)
            throw new EvaluationException("Division by zero.");

        // values are already fitted: signed ones sign extended, unsigned ones zero extended
        return op switch
        {
            "+" => CValue.Integer(type, x + y),
            "-" => CValue.Integer(type, x - y),
            "*" => CValue.Integer(type, x * y),
            "/" => CValue.Integer(type, x / y),
            "%" => CValue.Integer(type, x % y),
            "&" => CValue.Integer(type, x & y),
            "|" => CValue.Integer(type, x | y),
            "^" => CValue.Integer(type, x ^ y),
            "<" => Boolean(x < y),
            ">" => Boolean(x > y),
            "<=" => Boolean(x <= y),
            ">=" => Boolean(x >= y),
            "==" => Boolean(x == y),
            "!=" => Boolean(x != y),
            _ => throw new EvaluationException($"Unknown operator '{op}'."),
        };
    }

    private static CValue PointerBinary(string op, CValue left, CValue right, IMemoryReader m)
    {
        var lp = left.Type.IsPointer;
        var rp = right.Type.IsPointer;
        var a = left.AsInteger(m) & 0xffff;
        var b = right.AsInteger(m) & 0xffff;

        switch (op)
        {
            case "+" when lp && right.Type.IsInteger:
                return CValue.Integer(left.Type, a + right.AsInteger(m) * Step(left.Type));
            case "+" when rp && left.Type.IsInteger:
                return CValue.Integer(right.Type, b + left.AsInteger(m) * Step(right.Type));
            case "-" when lp && right.Type.IsInteger:
                return CValue.Integer(left.Type, a - right.AsInteger(m) * Step(left.Type));
            case "-" when lp && rp:
                return CValue.Integer(CType.Int, (a - b) / Step(left.Type));
        }

        // comparisons, with integers too (eg p == 0)
        if (!(lp || left.Type.IsInteger) || !(rp || right.Type.IsInteger))
            throw new EvaluationException($"'{op}' can't be used with '{left.Type.DisplayName}' and '{right.Type.DisplayName}'.");

        return op switch
        {
            "==" => Boolean(a == b),
            "!=" => Boolean(a != b),
            "<" => Boolean(a < b),
            ">" => Boolean(a > b),
            "<=" => Boolean(a <= b),
            ">=" => Boolean(a >= b),
            _ => throw new EvaluationException($"'{op}' can't be used with '{left.Type.DisplayName}' and '{right.Type.DisplayName}'."),
        };
    }

    /// <summary>How far a pointer moves for each element; void pointers move by bytes, as GCC does.</summary>
    private static long Step(CType pointer) => pointer.Element is { Size: > 0 } e ? e.Size : 1;
}
