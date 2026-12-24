namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// What the binder decides once Roslyn has answered: decisions over enums and truth values, each proven in the build (ADR-16). Asking
    /// Roslyn is not. The rules are written against the order of the enums or from the result back to the input, not as a copy of the code.
    /// </summary>
    internal static class BindingDecisions
    {
        /// <summary>The integer type behind a type of .NET; null for any other, also for <c>char</c>, <c>decimal</c> and <c>nint</c>.</summary>
        [Verify]
        public static IrNumber? NumberOf(SpecialType type)
        {
            // Both enums list the integer types in the same order without a gap.
            Spec.Ensures((IrNumber? r) => r.HasValue == (type >= SpecialType.System_SByte && type <= SpecialType.System_UInt64));
            Spec.Ensures((IrNumber? r) => !r.HasValue || (int)r.GetValueOrDefault() == (int)type - (int)SpecialType.System_SByte);

            switch (type)
            {
                case SpecialType.System_SByte: return IrNumber.SByte;
                case SpecialType.System_Byte: return IrNumber.Byte;
                case SpecialType.System_Int16: return IrNumber.Int16;
                case SpecialType.System_UInt16: return IrNumber.UInt16;
                case SpecialType.System_Int32: return IrNumber.Int32;
                case SpecialType.System_UInt32: return IrNumber.UInt32;
                case SpecialType.System_Int64: return IrNumber.Int64;
                case SpecialType.System_UInt64: return IrNumber.UInt64;
                default: return null;
            }
        }

        /// <summary>The type in which a contract reads a type of .NET; null for one outside the profile.</summary>
        [Verify]
        public static IrType? TypeOf(SpecialType type)
        {
            Spec.Ensures((IrType? r) => r.HasValue == (type == SpecialType.System_Boolean || type >= SpecialType.System_SByte && type <= SpecialType.System_UInt64));
            Spec.Ensures((IrType? r) => (r.HasValue && r.GetValueOrDefault() == IrType.Bool) == (type == SpecialType.System_Boolean));
            Spec.Ensures((IrType? r) => (r.GetValueOrDefault() == IrType.Int32) == (type >= SpecialType.System_SByte && type <= SpecialType.System_Int32));
            Spec.Ensures((IrType? r) => (r.GetValueOrDefault() == IrType.UInt32) == (type == SpecialType.System_UInt32));
            Spec.Ensures((IrType? r) => (r.GetValueOrDefault() == IrType.Int64) == (type == SpecialType.System_Int64));
            Spec.Ensures((IrType? r) => (r.GetValueOrDefault() == IrType.UInt64) == (type == SpecialType.System_UInt64));

            return type == SpecialType.System_Boolean ? IrType.Bool : NumberOf(type) is { } number ? number.Type() : (IrType?)null;
        }

        /// <summary>Whether a rule can speak about this kind of method: an ordinary one, or an accessor of a property or an indexer.</summary>
        [Verify]
        public static bool CanCarryARule(MethodKind kind)
        {
            // The three stand next to each other in the enum; everything before and after them is refused.
            Spec.Ensures((bool r) => r == !(kind < MethodKind.Ordinary || kind > MethodKind.PropertySet));

            return kind is MethodKind.Ordinary or MethodKind.PropertyGet or MethodKind.PropertySet;
        }

        /// <summary>Whether a built-in conversion converts the integers behind an enum: one of the two types is an enum.</summary>
        [Verify]
        public static bool IsEnumConversion(TypeKind from, TypeKind to)
        {
            Spec.Ensures((bool r) => !r == (from != TypeKind.Enum && to != TypeKind.Enum));

            return from == TypeKind.Enum || to == TypeKind.Enum;
        }

        /// <summary>
        /// The operator of a contract for one of C#; null for one outside the profile. <c>&amp; | ^</c> of truth values, which do not short-circuit,
        /// are left out on purpose, so that the evaluation order stays unambiguous.
        /// </summary>
        /// <param name="integers">Whether the operator works on integers.</param>
        [Verify]
        public static IrOp? OperatorOf(BinaryOperatorKind kind, bool integers)
        {
            // From the result back: every operator of a contract comes from exactly one of C#, and IrOp.None, IrOp.Not and IrOp.Neg from none.
            // Nothing else is a result, not even a number without a name, so every other operator of C# gives null.
            Spec.Ensures((IrOp? r) => r.GetValueOrDefault() >= IrOp.None && r.GetValueOrDefault() <= IrOp.BitXor);
            Spec.Ensures((IrOp? r) => r.HasValue == (r.GetValueOrDefault() != IrOp.None) && r.GetValueOrDefault() != IrOp.Not && r.GetValueOrDefault() != IrOp.Neg);
            Spec.Ensures((IrOp? r) => (r.GetValueOrDefault() == IrOp.Add) == (kind == BinaryOperatorKind.Add) && (r.GetValueOrDefault() == IrOp.Sub) == (kind == BinaryOperatorKind.Subtract)
                && (r.GetValueOrDefault() == IrOp.Mul) == (kind == BinaryOperatorKind.Multiply) && (r.GetValueOrDefault() == IrOp.Div) == (kind == BinaryOperatorKind.Divide)
                && (r.GetValueOrDefault() == IrOp.Rem) == (kind == BinaryOperatorKind.Remainder));
            Spec.Ensures((IrOp? r) => (r.GetValueOrDefault() == IrOp.Eq) == (kind == BinaryOperatorKind.Equals) && (r.GetValueOrDefault() == IrOp.Ne) == (kind == BinaryOperatorKind.NotEquals)
                && (r.GetValueOrDefault() == IrOp.Lt) == (kind == BinaryOperatorKind.LessThan) && (r.GetValueOrDefault() == IrOp.Le) == (kind == BinaryOperatorKind.LessThanOrEqual)
                && (r.GetValueOrDefault() == IrOp.Gt) == (kind == BinaryOperatorKind.GreaterThan) && (r.GetValueOrDefault() == IrOp.Ge) == (kind == BinaryOperatorKind.GreaterThanOrEqual));
            Spec.Ensures((IrOp? r) => (r.GetValueOrDefault() == IrOp.And) == (kind == BinaryOperatorKind.ConditionalAnd) && (r.GetValueOrDefault() == IrOp.Or) == (kind == BinaryOperatorKind.ConditionalOr)
                && (r.GetValueOrDefault() == IrOp.BitAnd) == (integers && kind == BinaryOperatorKind.And) && (r.GetValueOrDefault() == IrOp.BitOr) == (integers && kind == BinaryOperatorKind.Or)
                && (r.GetValueOrDefault() == IrOp.BitXor) == (integers && kind == BinaryOperatorKind.ExclusiveOr));

            return kind switch
            {
                BinaryOperatorKind.Add => IrOp.Add,
                BinaryOperatorKind.Subtract => IrOp.Sub,
                BinaryOperatorKind.Multiply => IrOp.Mul,
                BinaryOperatorKind.Equals => IrOp.Eq,
                BinaryOperatorKind.NotEquals => IrOp.Ne,
                BinaryOperatorKind.LessThan => IrOp.Lt,
                BinaryOperatorKind.LessThanOrEqual => IrOp.Le,
                BinaryOperatorKind.GreaterThan => IrOp.Gt,
                BinaryOperatorKind.GreaterThanOrEqual => IrOp.Ge,
                BinaryOperatorKind.ConditionalAnd => IrOp.And,
                BinaryOperatorKind.ConditionalOr => IrOp.Or,
                BinaryOperatorKind.Divide => IrOp.Div,
                BinaryOperatorKind.Remainder => IrOp.Rem,
                BinaryOperatorKind.And when integers => IrOp.BitAnd,
                BinaryOperatorKind.Or when integers => IrOp.BitOr,
                BinaryOperatorKind.ExclusiveOr when integers => IrOp.BitXor,
                _ => null,
            };
        }

        /// <summary>
        /// Whether <c>+ - *</c> with a result of this integer type can be said in a contract that computes in <paramref name="type"/>. The result of an enum over
        /// a narrow type is cut to that type, which a contract cannot say.
        /// </summary>
        [Verify]
        public static bool ComputesIn(IrNumber result, IrType type)
        {
            Spec.Requires(result >= IrNumber.SByte && result <= IrNumber.UInt64);
            Spec.Ensures((bool r) => r == (result == IrNumber.Int32 && type == IrType.Int32 || result == IrNumber.UInt32 && type == IrType.UInt32
                || result == IrNumber.Int64 && type == IrType.Int64 || result == IrNumber.UInt64 && type == IrType.UInt64));

            return result.Type() == type && result.Bits() >= 32;
        }

        /// <summary>Whether the operator compares two values: only then a <c>Nullable</c> without a value still gives a truth value.</summary>
        [Verify]
        public static bool IsComparison(IrOp op)
        {
            // The six stand next to each other in the enum.
            Spec.Ensures((bool r) => r == !(op < IrOp.Eq || op > IrOp.Ge));

            return op is IrOp.Eq or IrOp.Ne or IrOp.Lt or IrOp.Le or IrOp.Gt or IrOp.Ge;
        }
    }
}
