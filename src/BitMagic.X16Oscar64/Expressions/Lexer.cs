using System.Globalization;

namespace BitMagic.X16Oscar64.Expressions;

public enum TokenKind
{
    End,
    Integer,
    Float,
    Char,
    Identifier,
    Punctuator,
}

public readonly record struct Token(TokenKind Kind, string Text, int Position, long IntegerValue = 0, double FloatValue = 0, bool Unsigned = false, bool Long = false);

public sealed class EvaluationException(string message) : Exception(message);

/// <summary>Splits a C expression into tokens. Integers can be decimal, <c>0x</c> hex, <c>$</c> hex (as in 6502 code), <c>0b</c> binary or octal.</summary>
public static class Lexer
{
    private static readonly string[] Punctuators =
    [
        "->", "<<", ">>", "<=", ">=", "==", "!=", "&&", "||",
        "(", ")", "[", "]", ".", "*", "&", "+", "-", "~", "!", "/", "%", "<", ">", "^", "|", "?", ":", ",",
    ];

    public static List<Token> Tokenise(string text)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }

            var start = i;
            if (char.IsDigit(c) || (c == '.' && i + 1 < text.Length && char.IsDigit(text[i + 1])) || (c == '$' && i + 1 < text.Length && Uri.IsHexDigit(text[i + 1])))
            {
                tokens.Add(Number(text, ref i));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                    i++;
                tokens.Add(new Token(TokenKind.Identifier, text[start..i], start));
                continue;
            }

            if (c == '\'')
            {
                tokens.Add(CharLiteral(text, ref i));
                continue;
            }

            var p = Punctuators.FirstOrDefault(p => string.CompareOrdinal(text, i, p, 0, p.Length) == 0)
                ?? throw new EvaluationException($"Unexpected '{c}' at {i + 1}.");
            tokens.Add(new Token(TokenKind.Punctuator, p, start));
            i += p.Length;
        }
        tokens.Add(new Token(TokenKind.End, "", text.Length));
        return tokens;
    }

    private static Token Number(string text, ref int i)
    {
        var start = i;

        if (text[i] == '$')
        {
            i++;
            var digits = TakeWhile(text, ref i, Uri.IsHexDigit);
            return Suffix(text, ref i, start, ParseInteger(digits, 16, start));
        }

        if (text[i] == '0' && i + 1 < text.Length && (text[i + 1] is 'x' or 'X'))
        {
            i += 2;
            var digits = TakeWhile(text, ref i, Uri.IsHexDigit);
            return Suffix(text, ref i, start, ParseInteger(digits, 16, start));
        }

        if (text[i] == '0' && i + 1 < text.Length && (text[i + 1] is 'b' or 'B'))
        {
            i += 2;
            var digits = TakeWhile(text, ref i, ch => ch is '0' or '1');
            return Suffix(text, ref i, start, ParseInteger(digits, 2, start));
        }

        var whole = TakeWhile(text, ref i, char.IsDigit);
        var isFloat = false;
        if (i < text.Length && text[i] == '.')
        {
            isFloat = true;
            i++;
            TakeWhile(text, ref i, char.IsDigit);
        }
        if (i < text.Length && (text[i] is 'e' or 'E'))
        {
            isFloat = true;
            i++;
            if (i < text.Length && (text[i] is '+' or '-'))
                i++;
            TakeWhile(text, ref i, char.IsDigit);
        }

        if (isFloat)
        {
            var number = text[start..i];
            if (i < text.Length && (text[i] is 'f' or 'F'))
                i++;
            if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                throw new EvaluationException($"Bad number '{number}'.");
            return new Token(TokenKind.Float, text[start..i], start, FloatValue: d);
        }

        var value = whole.Length > 1 && whole[0] == '0' ? ParseInteger(whole[1..], 8, start) : ParseInteger(whole, 10, start);
        return Suffix(text, ref i, start, value);
    }

    private static Token Suffix(string text, ref int i, int start, long value)
    {
        bool unsigned = false, isLong = false;
        while (i < text.Length && (text[i] is 'u' or 'U' or 'l' or 'L'))
        {
            if (text[i] is 'u' or 'U') unsigned = true; else isLong = true;
            i++;
        }
        if (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
            throw new EvaluationException($"Bad number at {start + 1}.");
        return new Token(TokenKind.Integer, text[start..i], start, value, Unsigned: unsigned, Long: isLong);
    }

    private static long ParseInteger(string digits, int radix, int position)
    {
        if (digits.Length == 0)
            throw new EvaluationException($"Bad number at {position + 1}.");
        try
        {
            return (long)Convert.ToUInt64(digits, radix);
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            throw new EvaluationException($"Bad number at {position + 1}.");
        }
    }

    private static Token CharLiteral(string text, ref int i)
    {
        var start = i;
        i++; // '
        if (i >= text.Length)
            throw new EvaluationException("Unfinished character.");

        long value;
        if (text[i] == '\\')
        {
            i++;
            if (i >= text.Length)
                throw new EvaluationException("Unfinished character.");
            var e = text[i++];
            value = e switch
            {
                'n' => 10,
                'r' => 13,
                't' => 9,
                '0' => 0,
                '\\' => '\\',
                '\'' => '\'',
                '"' => '"',
                'x' => ParseInteger(TakeWhile(text, ref i, Uri.IsHexDigit), 16, start),
                _ => throw new EvaluationException($"Unknown escape '\\{e}'."),
            };
        }
        else
            value = text[i++];

        if (i >= text.Length || text[i] != '\'')
            throw new EvaluationException("Unfinished character.");
        i++;
        return new Token(TokenKind.Char, text[start..i], start, value);
    }

    private static string TakeWhile(string text, ref int i, Func<char, bool> test)
    {
        var start = i;
        while (i < text.Length && test(text[i]))
            i++;
        return text[start..i];
    }
}
