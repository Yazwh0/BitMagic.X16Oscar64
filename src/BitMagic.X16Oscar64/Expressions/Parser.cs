using BitMagic.X16Oscar64.Types;
using BitMagic.X16Oscar64.Values;

namespace BitMagic.X16Oscar64.Expressions;

public abstract record Expr;
public sealed record LiteralExpr(CValue Value) : Expr;
public sealed record NameExpr(string Name) : Expr;
public sealed record MemberExpr(Expr Target, string Member, bool Arrow) : Expr;
public sealed record IndexExpr(Expr Target, Expr Index) : Expr;
public sealed record UnaryExpr(string Op, Expr Operand) : Expr;
public sealed record CastExpr(CType Type, Expr Operand) : Expr;
public sealed record BinaryExpr(string Op, Expr Left, Expr Right) : Expr;
public sealed record ConditionalExpr(Expr Condition, Expr IfTrue, Expr IfFalse) : Expr;
public sealed record SizeofTypeExpr(CType Type) : Expr;
public sealed record SizeofExpr(Expr Operand) : Expr;

/// <summary>
/// A recursive descent parser for C expressions: what a watch, hover or breakpoint condition needs.
/// No assignment, increments, function calls or comma operator, so evaluating never changes anything.
/// </summary>
public sealed class Parser
{
    private readonly List<Token> _tokens;
    private readonly Func<string, CType?> _namedType;
    private int _pos;

    private static readonly string[][] BinaryLevels =
    [
        ["||"],
        ["&&"],
        ["|"],
        ["^"],
        ["&"],
        ["==", "!="],
        ["<", ">", "<=", ">="],
        ["<<", ">>"],
        ["+", "-"],
        ["*", "/", "%"],
    ];

    private static readonly HashSet<string> TypeWords =
        ["void", "char", "short", "int", "long", "float", "double", "bool", "signed", "unsigned", "const", "volatile", "struct", "union", "enum"];

    /// <param name="namedType">finds a struct, enum or typedef name (without the keyword), or null</param>
    private Parser(string text, Func<string, CType?> namedType)
    {
        _tokens = Lexer.Tokenise(text);
        _namedType = namedType;
    }

    public static Expr Parse(string text, Func<string, CType?> namedType)
    {
        var parser = new Parser(text, namedType);
        var expr = parser.Conditional();
        if (parser.Peek.Kind != TokenKind.End)
            throw new EvaluationException($"Unexpected '{parser.Peek.Text}' at {parser.Peek.Position + 1}.");
        return expr;
    }

    private Token Peek => _tokens[_pos];
    private Token PeekAt(int offset) => _tokens[Math.Min(_pos + offset, _tokens.Count - 1)];
    private Token Next() => _tokens[_pos++];
    private bool Is(string punctuator) => Peek.Kind == TokenKind.Punctuator && Peek.Text == punctuator;

    private bool Accept(string punctuator)
    {
        if (!Is(punctuator))
            return false;
        _pos++;
        return true;
    }

    private void Expect(string punctuator)
    {
        if (!Accept(punctuator))
            throw new EvaluationException(Peek.Kind == TokenKind.End ? $"Expected '{punctuator}'." : $"Expected '{punctuator}' at {Peek.Position + 1}.");
    }

    private Expr Conditional()
    {
        var condition = Binary(0);
        if (!Accept("?"))
            return condition;
        var ifTrue = Conditional();
        Expect(":");
        var ifFalse = Conditional();
        return new ConditionalExpr(condition, ifTrue, ifFalse);
    }

    private Expr Binary(int level)
    {
        if (level == BinaryLevels.Length)
            return Unary();

        var left = Binary(level + 1);
        while (Peek.Kind == TokenKind.Punctuator && BinaryLevels[level].Contains(Peek.Text))
        {
            var op = Next().Text;
            left = new BinaryExpr(op, left, Binary(level + 1));
        }
        return left;
    }

    private Expr Unary()
    {
        if (Peek.Kind == TokenKind.Punctuator && Peek.Text is "-" or "+" or "!" or "~" or "*" or "&")
        {
            var op = Next().Text;
            return new UnaryExpr(op, Unary());
        }

        if (Peek.Kind == TokenKind.Identifier && Peek.Text == "sizeof")
        {
            Next();
            if (Is("(") && StartsType(1))
            {
                Next();
                var type = TypeName();
                Expect(")");
                return new SizeofTypeExpr(type);
            }
            return new SizeofExpr(Unary());
        }

        if (Is("(") && StartsType(1))
        {
            Next();
            var type = TypeName();
            Expect(")");
            return new CastExpr(type, Unary());
        }

        return Postfix(Primary());
    }

    private Expr Postfix(Expr expr)
    {
        while (true)
        {
            if (Accept("["))
            {
                var index = Conditional();
                Expect("]");
                expr = new IndexExpr(expr, index);
            }
            else if (Is(".") || Is("->"))
            {
                var arrow = Next().Text == "->";
                if (Peek.Kind != TokenKind.Identifier)
                    throw new EvaluationException($"Expected a member name after '{(arrow ? "->" : ".")}'.");
                expr = new MemberExpr(expr, Next().Text, arrow);
            }
            else
                return expr;
        }
    }

    private Expr Primary()
    {
        var t = Next();
        switch (t.Kind)
        {
            case TokenKind.Integer:
                return new LiteralExpr(IntegerLiteral(t));
            case TokenKind.Float:
                return new LiteralExpr(CValue.Float(t.FloatValue));
            case TokenKind.Char:
                // a character constant is an int in C
                return new LiteralExpr(CValue.Integer(CType.Int, t.IntegerValue));
            case TokenKind.Identifier:
                return t.Text switch
                {
                    "true" => new LiteralExpr(CValue.Integer(CType.Bool, 1)),
                    "false" => new LiteralExpr(CValue.Integer(CType.Bool, 0)),
                    "NULL" or "nullptr" => new LiteralExpr(CValue.Integer(CType.PointerTo(CType.Void), 0)),
                    _ => new NameExpr(t.Text),
                };
            case TokenKind.Punctuator when t.Text == "(":
                var inner = Conditional();
                Expect(")");
                return inner;
            case TokenKind.End:
                throw new EvaluationException("Expected a value.");
            default:
                throw new EvaluationException($"Unexpected '{t.Text}' at {t.Position + 1}.");
        }
    }

    /// <summary>The smallest of int, unsigned int, long, unsigned long that holds the value, as C does with Oscar64's sizes.</summary>
    private static CValue IntegerLiteral(Token t)
    {
        var v = t.IntegerValue;
        var isDecimal = char.IsDigit(t.Text[0]) && !(t.Text.Length > 1 && t.Text[0] == '0');
        CType type;
        if (!t.Long && !t.Unsigned && v <= short.MaxValue) type = CType.Int;
        else if (!t.Long && (t.Unsigned || !isDecimal) && v <= ushort.MaxValue) type = CType.UnsignedInt;
        else if (!t.Unsigned && v <= int.MaxValue) type = CType.Long;
        else type = CType.UnsignedLong;
        return CValue.Integer(type, v);
    }

    private bool StartsType(int offset)
    {
        var t = PeekAt(offset);
        return t.Kind == TokenKind.Identifier && (TypeWords.Contains(t.Text) || _namedType(t.Text) is not null);
    }

    private CType TypeName()
    {
        bool? signed = null;
        var longs = 0;
        var shorts = 0;
        string? baseWord = null;
        CType? named = null;

        while (Peek.Kind == TokenKind.Identifier && (TypeWords.Contains(Peek.Text) || (named is null && baseWord is null && signed is null && longs == 0 && shorts == 0 && _namedType(Peek.Text) is not null)))
        {
            var word = Next().Text;
            switch (word)
            {
                case "const" or "volatile":
                    break;
                case "signed":
                    signed = true;
                    break;
                case "unsigned":
                    signed = false;
                    break;
                case "long":
                    longs++;
                    break;
                case "short":
                    shorts++;
                    break;
                case "struct" or "union" or "enum":
                    if (Peek.Kind != TokenKind.Identifier)
                        throw new EvaluationException($"Expected a name after '{word}'.");
                    var name = Next().Text;
                    named = _namedType(name) ?? throw new EvaluationException($"Unknown type '{word} {name}'.");
                    break;
                case "void" or "char" or "int" or "float" or "double" or "bool":
                    baseWord = word;
                    break;
                default:
                    named = _namedType(word);
                    break;
            }
        }

        var type = named ?? (baseWord, signed, longs, shorts) switch
        {
            ("void", _, _, _) => CType.Void,
            ("bool", _, _, _) => CType.Bool,
            ("float" or "double", _, _, _) => CType.Float,
            ("char", true, _, _) => CType.SignedChar,
            ("char", _, _, _) => CType.Char,
            (_, var s, > 0, _) => s == false ? CType.UnsignedLong : CType.Long,
            (_, var s, _, _) => s == false ? CType.UnsignedInt : CType.Int, // int, short (16 bits in Oscar64), signed, unsigned
        };

        while (Accept("*"))
        {
            while (Peek.Kind == TokenKind.Identifier && Peek.Text is "const" or "volatile")
                Next();
            type = CType.PointerTo(type);
        }
        return type;
    }
}
