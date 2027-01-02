using System.Numerics;

namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// The number that stands for a text in a rule and in the model (ADR-21, ADR-71): its first character, 0 for the empty text, and below it 80 bits. For the decimal text of a <c>long</c> these are a 1
    /// and the <c>long</c> in 64 bits, so that no two of them share a number; for every other text they are the first six bytes of the SHA-256 of its UTF-16 code units. Whoever uses it for a proof has
    /// to check with <see cref="Collide"/> that the texts of the proof have different numbers.
    /// </summary>
    public static class IrText
    {
        /// <summary>The class and the field that hold the number.</summary>
        public static readonly IrField Field = new IrField("System.String", "value");

        /// <summary>The field that holds the length. Only the lower 31 bits count, so that a proof about every content of the field is one about every length.</summary>
        public static readonly IrField Length = new IrField("System.String", "length");

        /// <summary>The bits of <see cref="Length"/> that count.</summary>
        public const int LengthMask = int.MaxValue;

        /// <summary>The bits below the first character.</summary>
        private const int Rest = 80;

        public static BigInteger Number(string text)
        {
            var first = (BigInteger)(text.Length == 0 ? 0 : text[0]) << Rest;
            return first + (Written(text) is { } value ? (BigInteger.One << 64) + unchecked((ulong)value) : Hash(text));
        }

        /// <summary>The <c>long</c> with this decimal text, or null if it is the text of none, such as <c>"042"</c>.</summary>
        public static long? Written(string text)
            => text.Length <= 20 && long.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && value.ToString(System.Globalization.CultureInfo.InvariantCulture) == text ? value : (long?)null;

        /// <summary>
        /// The number of a literal in the recorded contract (spec/contract-ir-v1.md, section 2): the one that versions before 1.7.0 computed with. It only keeps the digest of an approved contract as it was.
        /// Nothing computes with it, and the record names the text beside it.
        /// </summary>
        public static long Recorded(string text)
        {
            const long mark = 0xDEC1;
            var first = (text.Length == 0 ? 0L : text[0]) << 48;
            if (text.Length <= 11 && int.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && value.ToString(System.Globalization.CultureInfo.InvariantCulture) == text)
            {
                return first | (mark << 32) | (uint)value;
            }

            var hash = Hash(text);
            return first | (hash >> 32 == mark ? hash ^ (1L << 32) : hash);
        }

        /// <summary>The first six bytes of the SHA-256 of the UTF-16 code units.</summary>
        private static long Hash(string text)
        {
            using var hash = System.Security.Cryptography.SHA256.Create();
            var bytes = new byte[text.Length * 2];
            for (var i = 0; i < text.Length; i++)
            {
                bytes[2 * i] = (byte)text[i];
                bytes[2 * i + 1] = (byte)(text[i] >> 8);
            }

            var digest = hash.ComputeHash(bytes);
            var number = 0L;
            for (var i = 5; i >= 0; i--)
            {
                number = (number << 8) | digest[i];
            }

            return number;
        }

        /// <summary>Whether two different texts have the same number, by the given function.</summary>
        public static bool Collide(IEnumerable<string> texts, System.Func<string, BigInteger> number)
            => texts.Distinct(StringComparer.Ordinal).GroupBy(number).Any(g => g.Skip(1).Any());

        /// <summary>The texts a rule names.</summary>
        public static IEnumerable<string> In(IrRule rule)
            => new[] { rule.Requires, rule.Ensures }.Concat(rule.Throws.Select(t => t.Condition)).Concat(rule.Observed.Select(o => o.Equal)).OfType<IrExpr>().SelectMany(In).Concat(rule.Observed.SelectMany(o => o.Text is { } joined ? joined.Texts : o.Key?.Constant?.Text is { } key ? new[] { key } : []));

        public static IEnumerable<string> In(IrExpr e) => e.Children.SelectMany(In).Concat(e.Text is { } text ? new[] { text } : []);
    }
}
