namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// The number that stands for a text in a rule and in the model (ADR-21): the first eight bytes of the SHA-256 of its UTF-16 code units. Whoever
    /// uses it for a proof has to check with <see cref="Collide"/> that the texts of the proof have different numbers.
    /// </summary>
    public static class IrText
    {
        /// <summary>The class and the field that hold the number.</summary>
        public static readonly IrField Field = new IrField("System.String", "value");

        public static long Number(string text)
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
            for (var i = 7; i >= 0; i--)
            {
                number = (number << 8) | digest[i];
            }

            return number;
        }

        /// <summary>Whether two different texts have the same number, by the given function.</summary>
        public static bool Collide(IEnumerable<string> texts, System.Func<string, long> number)
            => texts.Distinct(StringComparer.Ordinal).GroupBy(number).Any(g => g.Skip(1).Any());

        /// <summary>The texts a rule names.</summary>
        public static IEnumerable<string> In(IrRule rule)
            => new[] { rule.Requires, rule.Ensures }.Concat(rule.Throws.Select(t => t.Condition)).OfType<IrExpr>().SelectMany(In);

        public static IEnumerable<string> In(IrExpr e) => e.Children.SelectMany(In).Concat(e.Text is { } text ? new[] { text } : new string[0]);
    }
}
