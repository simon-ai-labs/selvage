namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// The number that stands for a text in a rule and in the model (ADR-21): its first character in the upper 16 bits, 0 for the empty text, and below it the first six bytes of the
    /// SHA-256 of its UTF-16 code units. Whoever uses it for a proof has to check with <see cref="Collide"/> that the texts of the proof have different numbers.
    /// </summary>
    public static class IrText
    {
        /// <summary>The class and the field that hold the number.</summary>
        public static readonly IrField Field = new IrField("System.String", "value");

        /// <summary>The field that holds the length. Only the lower 31 bits count, so that a proof about every content of the field is one about every length.</summary>
        public static readonly IrField Length = new IrField("System.String", "length");

        /// <summary>The bits of <see cref="Length"/> that count.</summary>
        public const int LengthMask = int.MaxValue;

        /// <summary>16 bits below the first character that only the decimal texts of an <c>int</c> have; the <c>int</c> itself stands below them (ADR-64).</summary>
        private const long DecimalMark = 0xDEC1;

        public static long Number(string text)
        {
            if (text.Length <= 11 && int.TryParse(text, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && value.ToString(System.Globalization.CultureInfo.InvariantCulture) == text)
            {
                return ((long)text[0] << 48) | (DecimalMark << 32) | (uint)value;
            }

            using var hash = System.Security.Cryptography.SHA256.Create();
            var bytes = new byte[text.Length * 2];
            for (var i = 0; i < text.Length; i++)
            {
                bytes[2 * i] = (byte)text[i];
                bytes[2 * i + 1] = (byte)(text[i] >> 8);
            }

            var digest = hash.ComputeHash(bytes);
            var number = text.Length == 0 ? 0L : text[0];
            for (var i = 5; i >= 0; i--)
            {
                number = (number << 8) | digest[i];
            }

            return ((number >> 32) & 0xFFFF) == DecimalMark ? number ^ (1L << 32) : number;
        }

        /// <summary>Whether two different texts have the same number, by the given function.</summary>
        public static bool Collide(IEnumerable<string> texts, System.Func<string, long> number)
            => texts.Distinct(StringComparer.Ordinal).GroupBy(number).Any(g => g.Skip(1).Any());

        /// <summary>The texts a rule names.</summary>
        public static IEnumerable<string> In(IrRule rule)
            => new[] { rule.Requires, rule.Ensures }.Concat(rule.Throws.Select(t => t.Condition)).Concat(rule.Observed.Select(o => o.Equal)).OfType<IrExpr>().SelectMany(In).Concat(rule.Observed.SelectMany(o => o.Text is { } joined ? joined.Texts : o.Key?.Constant?.Text is { } key ? new[] { key } : new string[0]));

        public static IEnumerable<string> In(IrExpr e) => e.Children.SelectMany(In).Concat(e.Text is { } text ? new[] { text } : new string[0]);
    }
}
