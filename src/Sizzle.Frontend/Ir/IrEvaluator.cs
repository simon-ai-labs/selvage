using System;
using System.Collections.Generic;
using System.Numerics;

namespace Sizzle.Frontend.Ir
{
    /// <summary>Ergebnis einer Auswertung: ein Wert oder der Fehlerzustand eines geprueften Ueberlaufs.</summary>
    public readonly struct IrValue : IEquatable<IrValue>
    {
        private IrValue(bool overflow, IrType type, BigInteger number)
        {
            IsOverflow = overflow; Type = type; Number = number;
        }

        public bool IsOverflow { get; }
        public IrType Type { get; }

        /// <summary>Ganzzahlwert, bei Bool 0 oder 1.</summary>
        public BigInteger Number { get; }

        public bool IsTrue => !IsOverflow && Type == IrType.Bool && Number.IsOne;

        public static IrValue Overflow => new IrValue(true, IrType.Bool, BigInteger.Zero);
        public static IrValue Of(bool value) => new IrValue(false, IrType.Bool, value ? BigInteger.One : BigInteger.Zero);
        public static IrValue Of(int value) => new IrValue(false, IrType.Int32, value);
        public static IrValue Of(long value) => new IrValue(false, IrType.Int64, value);
        public static IrValue Of(IrType type, BigInteger value) => new IrValue(false, type, value);

        public bool Equals(IrValue other) => IsOverflow == other.IsOverflow && (IsOverflow || (Type == other.Type && Number == other.Number));
        public override bool Equals(object? obj) => obj is IrValue v && Equals(v);
        public override int GetHashCode() => IsOverflow ? -1 : Number.GetHashCode() ^ (int)Type;

        public override string ToString()
            => IsOverflow ? "overflow" : Type == IrType.Bool ? (Number.IsOne ? "true" : "false") : Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Unabhaengiger Auswerter der Vertragsdarstellung (LS-15). Rechnet auf mathematischen
    /// ganzen Zahlen und bildet Breite, Vorzeichen und Ueberlaufmodus explizit nach, statt die
    /// C#-Operatoren des Wirtsprogramms zu verwenden. Die Lean-Semantik in
    /// proofs/Sizzle/Expr.lean folgt denselben Regeln; tests/ContractSemantics vergleicht
    /// beide mit kompiliertem C#.
    /// </summary>
    public static class IrEvaluator
    {
        public static IrValue Evaluate(IrExpr e, IReadOnlyList<IrValue> parameters, IrValue? result)
        {
            switch (e.Kind)
            {
                case IrKind.Const:
                    return e.Type == IrType.Bool
                        ? IrValue.Of(e.Value == "true")
                        : IrValue.Of(e.Type, BigInteger.Parse(e.Value!, System.Globalization.CultureInfo.InvariantCulture));
                case IrKind.Param:
                    return parameters[e.Index];
                case IrKind.Result:
                    return result ?? throw new InvalidOperationException("Kein Ergebnis gebunden.");
                case IrKind.Widen:
                {
                    var v = Evaluate(e.Children[0], parameters, result);
                    return v.IsOverflow ? v : IrValue.Of(IrType.Int64, v.Number);
                }

                case IrKind.Unary:
                {
                    var v = Evaluate(e.Children[0], parameters, result);
                    if (v.IsOverflow)
                    {
                        return v;
                    }

                    return e.Op == IrOp.Not ? IrValue.Of(v.Number.IsZero) : Fit(e.Type, -v.Number, e.Checked);
                }

                case IrKind.Cond:
                {
                    var c = Evaluate(e.Children[0], parameters, result);
                    if (c.IsOverflow)
                    {
                        return c;
                    }

                    // Nur der gewaehlte Zweig wird ausgewertet.
                    return Evaluate(e.Children[c.Number.IsOne ? 1 : 2], parameters, result);
                }

                case IrKind.Binary:
                {
                    var l = Evaluate(e.Children[0], parameters, result);
                    if (l.IsOverflow)
                    {
                        return l;
                    }

                    // Kurzschluss: der rechte Operand wird nicht ausgewertet und kann nicht ueberlaufen.
                    if (e.Op == IrOp.And && l.Number.IsZero)
                    {
                        return IrValue.Of(false);
                    }

                    if (e.Op == IrOp.Or && l.Number.IsOne)
                    {
                        return IrValue.Of(true);
                    }

                    var r = Evaluate(e.Children[1], parameters, result);
                    if (r.IsOverflow)
                    {
                        return r;
                    }

                    switch (e.Op)
                    {
                        case IrOp.And:
                        case IrOp.Or:
                            return r;
                        case IrOp.Add: return Fit(e.Type, l.Number + r.Number, e.Checked);
                        case IrOp.Sub: return Fit(e.Type, l.Number - r.Number, e.Checked);
                        case IrOp.Eq: return IrValue.Of(l.Number == r.Number);
                        case IrOp.Ne: return IrValue.Of(l.Number != r.Number);
                        case IrOp.Lt: return IrValue.Of(l.Number < r.Number);
                        case IrOp.Le: return IrValue.Of(l.Number <= r.Number);
                        case IrOp.Gt: return IrValue.Of(l.Number > r.Number);
                        case IrOp.Ge: return IrValue.Of(l.Number >= r.Number);
                    }

                    break;
                }
            }

            throw new InvalidOperationException("Nicht typgepruefter Knoten " + e.Kind + "/" + e.Op + ".");
        }

        /// <summary>Checked: Fehlerzustand ausserhalb des Bereichs. Unchecked: modulo 2^Breite, vorzeichenbehaftet gedeutet.</summary>
        private static IrValue Fit(IrType type, BigInteger exact, bool isChecked)
        {
            var bits = type == IrType.Int32 ? 32 : 64;
            var min = -(BigInteger.One << (bits - 1));
            var max = (BigInteger.One << (bits - 1)) - 1;
            if (exact >= min && exact <= max)
            {
                return IrValue.Of(type, exact);
            }

            if (isChecked)
            {
                return IrValue.Overflow;
            }

            var modulus = BigInteger.One << bits;
            var wrapped = ((exact % modulus) + modulus) % modulus;
            return IrValue.Of(type, wrapped > max ? wrapped - modulus : wrapped);
        }
    }
}
