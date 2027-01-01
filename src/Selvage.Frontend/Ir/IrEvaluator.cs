namespace Selvage.Frontend.Ir
{
    /// <summary>Result of an evaluation: a value or the error state of a checked overflow or a division by zero.</summary>
    public readonly struct IrValue : IEquatable<IrValue>
    {
        private IrValue(bool overflow, IrType type, BigInteger number)
        {
            IsOverflow = overflow; Type = type; Number = number;
        }

        public bool IsOverflow { get; }
        public IrType Type { get; }

        /// <summary>Integer value, 0 or 1 for Bool, unsigned IEEE bits for Single and Double, units of 10^-28 for Decimal.</summary>
        public BigInteger Number { get; }

        public bool IsTrue => !IsOverflow && Type == IrType.Bool && Number.IsOne;

        public static IrValue Overflow => new IrValue(true, IrType.Bool, BigInteger.Zero);
        public static IrValue Of(bool value) => new IrValue(false, IrType.Bool, value ? BigInteger.One : BigInteger.Zero);
        public static IrValue Of(int value) => new IrValue(false, IrType.Int32, value);
        public static IrValue Of(long value) => new IrValue(false, IrType.Int64, value);
        public static IrValue Of(IrType type, BigInteger value) => new IrValue(false, type, value);

        public bool Equals(IrValue other) => IsOverflow == other.IsOverflow && (IsOverflow || (Type == other.Type && Number == other.Number));
        public override bool Equals(object? obj) => obj is IrValue v && Equals(v);
        public static bool operator ==(IrValue left, IrValue right) => left.Equals(right);
        public static bool operator !=(IrValue left, IrValue right) => !left.Equals(right);
        public override int GetHashCode() => IsOverflow ? -1 : Number.GetHashCode() ^ (int)Type;

        public override string ToString()
            => IsOverflow ? "overflow" : Type == IrType.Bool ? (Number.IsOne ? "true" : "false") : Type == IrType.Decimal ? IrDecimal.Text(Number) : Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>How the method has to end for an input.</summary>
    public readonly struct IrOutcome
    {
        public IrOutcome(bool isDefined, string? exception, int clause, bool overflows)
        {
            IsDefined = isDefined; Exception = exception; Clause = clause; Overflows = overflows;
        }

        /// <summary>False if a condition has no value or two ask for different exceptions. Then the rule does not hold, whatever the method does.</summary>
        public bool IsDefined { get; }

        /// <summary>The exception asked for, or null if the method has to return. Two exceptions are joined by "and".</summary>
        public string? Exception { get; }

        /// <summary>The position in <see cref="IrRule.Throws"/> that decided this, or -1.</summary>
        public int Clause { get; }

        /// <summary>That condition has no value.</summary>
        public bool Overflows { get; }
    }

    /// <summary>
    /// Independent evaluator of the contract representation (LS-15). Computes on mathematical
    /// integers and models width, sign and overflow mode explicitly, instead of using the
    /// C# operators of the host program. The Lean semantics in
    /// proofs/Selvage/Expr.lean follow the same rules. ClauseMeaningTests compares this
    /// evaluator with compiled C#, not the Lean side.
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
                    return result ?? throw new InvalidOperationException("No result bound.");
                case IrKind.Widen:
                case IrKind.WidenUn:
                case IrKind.WidenBig:
                {
                    var v = Evaluate(e.Children[0], parameters, result);
                    return v.IsOverflow ? v : IrValue.Of(e.Type, v.Number);
                }

                case IrKind.WidenDec:
                {
                    var v = Evaluate(e.Children[0], parameters, result);
                    return v.IsOverflow ? v : IrValue.Of(e.Type, v.Number * IrDecimal.One);
                }

                case IrKind.Unary:
                {
                    var v = Evaluate(e.Children[0], parameters, result);
                    if (v.IsOverflow)
                    {
                        return v;
                    }

                    if (e.Op == IrOp.IsNaN)
                    {
                        return IrValue.Of(FloatingOrder(v) is null);
                    }

                    if (e.Type is IrType.Single or IrType.Double)
                    {
                        return IrValue.Of(e.Type, v.Number ^ (BigInteger.One << (e.Type == IrType.Single ? 31 : 63)));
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

                    // Only the chosen branch is evaluated.
                    return Evaluate(e.Children[c.Number.IsOne ? 1 : 2], parameters, result);
                }

                case IrKind.Binary:
                {
                    var l = Evaluate(e.Children[0], parameters, result);
                    if (l.IsOverflow)
                    {
                        return l;
                    }

                    // Short-circuit: the right operand is not evaluated and cannot overflow.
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

                    if (l.Type is IrType.Single or IrType.Double)
                    {
                        if (FloatingOrder(l) is not { } left || FloatingOrder(r) is not { } right)
                        {
                            return IrValue.Of(e.Op == IrOp.Ne);
                        }

                        l = IrValue.Of(l.Type, left);
                        r = IrValue.Of(r.Type, right);
                    }

                    switch (e.Op)
                    {
                        case IrOp.And:
                        case IrOp.Or:
                            return r;
                        case IrOp.Add: return Fit(e.Type, l.Number + r.Number, e.Checked);
                        case IrOp.Sub: return Fit(e.Type, l.Number - r.Number, e.Checked);
                        case IrOp.Mul: return Fit(e.Type, l.Number * r.Number, e.Checked);
                        case IrOp.Div:
                        case IrOp.Rem:
                            // The smallest signed value by -1 throws in both operations.
                            var quotient = r.Number.IsZero ? IrValue.Overflow : Fit(e.Type, BigInteger.Divide(l.Number, r.Number), true);
                            return quotient.IsOverflow || e.Op == IrOp.Div ? quotient : IrValue.Of(e.Type, BigInteger.Remainder(l.Number, r.Number));
                        case IrOp.BitAnd: return IrValue.Of(e.Type, l.Number & r.Number);
                        case IrOp.BitOr: return IrValue.Of(e.Type, l.Number | r.Number);
                        case IrOp.BitXor: return IrValue.Of(e.Type, l.Number ^ r.Number);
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

            throw new InvalidOperationException("Node not type-checked: " + e.Kind + "/" + e.Op + ".");
        }

        /// <summary>
        /// What the rule asks for an admitted input, as <c>outcome</c> in proofs/Selvage/Program/Statements.lean gives it.
        /// <paramref name="inputs"/> are the values before the call.
        /// </summary>
        public static IrOutcome Outcome(IrRule rule, IReadOnlyList<IrValue> inputs)
        {
            string? expected = null;
            var decided = -1;
            for (var i = 0; i < rule.Throws.Count; i++)
            {
                var holds = Evaluate(rule.Throws[i].Condition, inputs, null);
                if (holds.IsOverflow || (holds.IsTrue && expected != null && expected != rule.Throws[i].Exception))
                {
                    return new IrOutcome(false, holds.IsOverflow ? null : expected + " and " + rule.Throws[i].Exception, i, holds.IsOverflow);
                }

                if (holds.IsTrue && expected is null)
                {
                    expected = rule.Throws[i].Exception;
                    decided = i;
                }
            }

            return new IrOutcome(true, expected, decided, false);
        }

        // IEEE magnitude bits increase through infinity. Reflect negatives around the common zero.
        private static BigInteger? FloatingOrder(IrValue value)
        {
            var single = value.Type == IrType.Single;
            var sign = BigInteger.One << (single ? 31 : 63);
            var magnitude = value.Number & (sign - 1);
            if (magnitude > (single ? 0x7f800000UL : 0x7ff0000000000000UL))
            {
                return null;
            }

            return value.Number >= sign ? -magnitude : magnitude;
        }

        /// <summary>Checked: error state outside the range. Unchecked: modulo 2^width, brought into the range of the type. A BigInteger has no range; a decimal is rounded and throws in every context.</summary>
        private static IrValue Fit(IrType type, BigInteger exact, bool isChecked)
        {
            if (type == IrType.BigInteger)
            {
                return IrValue.Of(type, exact);
            }

            if (type == IrType.Decimal)
            {
                return IrDecimal.Round(exact) is { } near ? IrValue.Of(type, near) : IrValue.Overflow;
            }

            var number = IrNumbers.Of(type)!.Value;
            if (number.Contains(exact))
            {
                return IrValue.Of(type, exact);
            }

            if (isChecked)
            {
                return IrValue.Overflow;
            }

            var modulus = BigInteger.One << number.Bits();
            var wrapped = ((exact % modulus) + modulus) % modulus;
            return IrValue.Of(type, wrapped > number.Max() ? wrapped - modulus : wrapped);
        }
    }
}
