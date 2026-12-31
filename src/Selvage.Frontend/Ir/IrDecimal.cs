namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// The numbers of <c>System.Decimal</c> as the contract representation has them (ADR-48): the whole number of units of 10^-28. How many digits behind
    /// the point a value was written with is not kept. The rounding follows proofs/Selvage/Decimal.lean and does not use the operators of the host.
    /// </summary>
    public static class IrDecimal
    {
        private const int Digits = 28;

        /// <summary>How many units one is.</summary>
        public static BigInteger One { get; } = BigInteger.Pow(10, Digits);

        private static readonly BigInteger Most = (BigInteger.One << 96) - 1;

        /// <summary>
        /// The nearest <c>decimal</c>: a multiple of the smallest power of ten that leaves at most 96 bits, halfway to the even neighbour. Null where .NET
        /// throws an <c>OverflowException</c>.
        /// </summary>
        public static BigInteger? Round(BigInteger exact)
        {
            var size = BigInteger.Abs(exact);
            var step = BigInteger.One;
            for (var i = 0; i <= Digits; i++)
            {
                var number = BigInteger.DivRem(size, step, out var rest);
                if (step < 2 * rest || (2 * rest == step && !number.IsEven))
                {
                    number++;
                }

                if (number <= Most)
                {
                    return exact.Sign * number * step;
                }

                step *= 10;
            }

            return null;
        }

        /// <summary>The number from the parts .NET keeps of it.</summary>
        public static BigInteger Units(decimal value)
        {
            var parts = decimal.GetBits(value);
            var number = (new BigInteger((uint)parts[2]) << 64) | (new BigInteger((uint)parts[1]) << 32) | (uint)parts[0];
            return number * BigInteger.Pow(10, Digits - ((parts[3] >> 16) & 0xFF)) * (parts[3] < 0 ? -1 : 1);
        }

        /// <summary>The number as a literal of C#, for example <c>19.99m</c>, without zeros at the end. The letter tells it from an integer where no type is at hand.</summary>
        public static string Text(BigInteger units)
        {
            var whole = BigInteger.DivRem(BigInteger.Abs(units), One, out var rest).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var digits = rest.ToString(System.Globalization.CultureInfo.InvariantCulture).PadLeft(Digits, '0').TrimEnd('0');
            return (units.Sign < 0 ? "-" : "") + whole + (digits.Length == 0 ? "" : "." + digits) + "m";
        }

        /// <summary>The number a text of <see cref="Text"/> stands for; null for any other text.</summary>
        public static BigInteger? Parse(string? text)
            => text is { Length: > 1 } && decimal.TryParse(text.Substring(0, text.Length - 1), System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var value)
                && Units(value) is var units && Text(units) == text ? units : (BigInteger?)null;
    }
}
