namespace Selvage.Cli.Pipeline;

/// <summary>
/// Cuts Lean source into pieces, far enough to tell code from comments and literals with text. Like the lexer of Lean it looks only at what begins at a position, never at what stands before it: a name and a number are read to
/// their end, and the next piece begins anew behind them.
/// </summary>
/// <remarks>
/// Written after Lean 4.37.1: <c>tokenFnAux</c>, <c>identFnAux</c>, <c>decimalNumberFn</c>, <c>charLitFnAux</c> and <c>whitespace</c> in <c>Lean/Parser/Basic.lean</c>, <c>isIdFirst</c> and <c>isIdRest</c> in
/// <c>Init/Meta/Defs.lean</c>. Whoever moves the pinned Lean compares them again. The table of tokens, which a library can add to, is not known here.
/// </remarks>
internal static class LeanTokens
{
    /// <summary>The characters besides those of ASCII that Lean takes for letters, by their first and last number (<c>isLetterLike</c>).</summary>
    private static readonly (int First, int Last)[] Letters =
        [(0x3B1, 0x3C9), (0x391, 0x3A9), (0x3CA, 0x3FB), (0x1F00, 0x1FFE), (0x2100, 0x214F), (0x1D49C, 0x1D59F), (0xC0, 0xFF), (0x100, 0x17F)];

    /// <summary>Those in between that are signs of their own: λ, Π, Σ, × and ÷.</summary>
    private static readonly int[] Signs = [0x3BB, 0x3A0, 0x3A3, 0xD7, 0xF7];

    /// <summary>What can also stand in a name, but not at its beginning (<c>isSubScriptAlnum</c>).</summary>
    private static readonly (int First, int Last)[] Subscripts = [(0x2080, 0x2089), (0x2090, 0x209C), (0x1D62, 0x1D6A), (0x2C7C, 0x2C7C)];

    /// <summary>The symbols of Lean whose last character could begin a comment or a literal: <c>{x : Int //-x = 1}</c> has no comment. Written after the table of tokens that <c>import Lean</c> brings.</summary>
    private static readonly string[] Symbols = ["//", "\\/", "<-", "]'", "×'", "⊕'", "Σ'", "``"];

    /// <summary>The position after the piece that begins at <paramref name="at"/>, and whether it is code. Comments and literals with text are no code.</summary>
    public static (int End, bool IsCode) Next(string source, int at) => source.AsSpan(at) switch
    {
        ['/', '-', ..] => (BlockComment(source, at), false),
        ['-', '-', ..] => (LineComment(source, at), false),
        ['"', ..] => (Text(source, at), false),
        ['\'', ..] when Character(source, at) is > 0 and var end => (end, false),
        ['r', '"' or '#', ..] when RawText(source, at) is > 0 and var end => (end, false),
        ['`', ..] when Name(source, at + 1) is > 0 and var end => (end, true),
        [>= '0' and <= '9', ..] => (Number(source, at), true),
        _ when Name(source, at) is > 0 and var end => (end, true),
        _ => (at + (Array.Find(Symbols, s => string.CompareOrdinal(source, at, s, 0, s.Length) == 0)?.Length ?? 1), true),
    };

    /// <summary>For Lean <c>/--</c> is one word that opens a comment, so <c>/--/</c> is not a complete one. Inside a comment it is.</summary>
    private static int BlockComment(string source, int at)
    {
        at += source.AsSpan(at).StartsWith("/--") ? 3 : 2;
        for (var depth = 1; depth > 0 && at < source.Length;)
        {
            var step = source.AsSpan(at) switch
            {
                ['/', '-', ..] => 1,
                ['-', '/', ..] => -1,
                _ => 0,
            };
            depth += step;
            at += step == 0 ? 1 : 2;
        }

        return at;
    }

    private static int LineComment(string source, int at) => source.IndexOf('\n', at) is >= 0 and var end ? end : source.Length;

    private static int Text(string source, int at)
    {
        for (at++; at < source.Length && source[at] != '"'; at++)
        {
            at += source[at] == '\\' ? 1 : 0;
        }

        return Math.Min(at + 1, source.Length);
    }

    /// <summary>The position after the literal of one character, or 0 if none begins here: <c>''</c> is none.</summary>
    private static int Character(string source, int at)
    {
        var inside = source.AsSpan(at + 1);
        var length = inside switch
        {
            [] or ['\'', ..] => 0,
            ['\\', 'x', ..] => 4,
            ['\\', 'u', ..] => 6,
            ['\\', ..] => 2,
            _ when Rune.DecodeFromUtf16(inside, out _, out var units) == System.Buffers.OperationStatus.Done => units,
            _ => 1,
        };
        return length > 0 && length < inside.Length && inside[length] == '\'' ? at + length + 2 : 0;
    }

    /// <summary>The position after the raw string, or 0 if none begins here: <c>r#x</c> is none.</summary>
    private static int RawText(string source, int at)
    {
        var quote = at + 1;
        while (quote < source.Length && source[quote] == '#')
        {
            quote++;
        }

        if (quote == source.Length || source[quote] != '"')
        {
            return 0;
        }

        var close = "\"" + source[(at + 1)..quote];
        return source.IndexOf(close, quote + 1, StringComparison.Ordinal) is >= 0 and var end ? end + close.Length : source.Length;
    }

    private static int Number(string source, int at)
    {
        if (source.AsSpan(at) is ['0', 'b' or 'B' or 'o' or 'O' or 'x' or 'X', ..])
        {
            var isHexadecimal = source[at + 1] is 'x' or 'X';
            return Digits(source, at + 2, isHexadecimal);
        }

        at = Digits(source, at);
        // In "1..2" the number ends in front of both dots.
        if (source.AsSpan(at) is ['.', not '.', ..])
        {
            at = Digits(source, at + 1);
        }

        return source.AsSpan(at) switch
        {
            ['e' or 'E', >= '0' and <= '9', ..] => Digits(source, at + 1),
            ['e' or 'E', '+' or '-', >= '0' and <= '9', ..] => Digits(source, at + 2),
            _ => at,
        };
    }

    private static int Digits(string source, int at, bool isHexadecimal = false)
    {
        while (at < source.Length && (source[at] == '_' || (isHexadecimal ? char.IsAsciiHexDigit(source[at]) : char.IsAsciiDigit(source[at]))))
        {
            at++;
        }

        return at;
    }

    /// <summary>The position after a name with its dots and its quoted parts, as <c>Foo.«a b».r</c>, or 0 if none begins here.</summary>
    private static int Name(string source, int at)
    {
        var end = Part(source, at);
        while (end > 0 && source.AsSpan(end) is ['.', ..] && Part(source, end + 1) is > 0 and var next)
        {
            end = next;
        }

        return end;
    }

    private static int Part(string source, int at)
    {
        if (at < source.Length && source[at] == '«')
        {
            return source.IndexOf('»', at) + 1;
        }

        var end = at;
        while (Rune.DecodeFromUtf16(source.AsSpan(end), out var letter, out var units) == System.Buffers.OperationStatus.Done && (IsFirst(letter.Value) || (end > at && IsRest(letter.Value))))
        {
            end += units;
        }

        return end > at ? end : 0;
    }

    private static bool IsFirst(int letter) => letter < 0x80 ? char.IsAsciiLetter((char)letter) || letter == '_' : IsIn(Letters, letter) && !Signs.Contains(letter);

    private static bool IsRest(int letter) => letter < 0x80 ? char.IsAsciiDigit((char)letter) || letter is '\'' or '!' or '?' : IsIn(Subscripts, letter);

    private static bool IsIn((int First, int Last)[] ranges, int letter) => Array.Exists(ranges, r => letter >= r.First && letter <= r.Last);
}
