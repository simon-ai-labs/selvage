namespace Selvage.Frontend.Ir
{
    /// <summary>
    /// The typing rules of the contract representation (spec/contract-ir-v1.md), as decisions over types alone. A node that passes here gets
    /// a meaning in the prover, so each decision is proven in the build (ADR-16). The walk over the nodes is not.
    /// </summary>
    public static class IrTyping
    {
        /// <summary>Whether a contract computes with the type.</summary>
        [Verify]
        public static bool IsInteger(IrType type)
        {
            Spec.Ensures((bool r) => r == (type == IrType.Int32 || type == IrType.Int64 || type == IrType.UInt32 || type == IrType.UInt64));

            return type is IrType.Int32 or IrType.Int64 or IrType.UInt32 or IrType.UInt64;
        }

        /// <summary><c>+ - *</c>: two integers of the result type, with or without overflow mode.</summary>
        [Verify]
        public static bool Arithmetic(IrType result, IrType left, IrType right)
        {
            Spec.Ensures((bool r) => r == ((result == IrType.Int32 || result == IrType.Int64 || result == IrType.UInt32 || result == IrType.UInt64) && left == result && right == result));

            return IsInteger(result) && left == result && right == result;
        }

        /// <summary><c>/ % &amp; | ^</c>: the same, but they have no overflow mode.</summary>
        [Verify]
        public static bool Unmoded(IrType result, IrType left, IrType right, bool isChecked)
        {
            Spec.Ensures((bool r) => r == ((result == IrType.Int32 || result == IrType.Int64 || result == IrType.UInt32 || result == IrType.UInt64)
                && left == result && right == result && !isChecked));

            return Arithmetic(result, left, right) && !isChecked;
        }

        /// <summary><c>&lt; &lt;= &gt; &gt;=</c>: two integers of the same type give a truth value.</summary>
        [Verify]
        public static bool Ordering(IrType result, IrType left, IrType right, bool isChecked)
        {
            Spec.Ensures((bool r) => r == (result == IrType.Bool && (left == IrType.Int32 || left == IrType.Int64 || left == IrType.UInt32 || left == IrType.UInt64)
                && right == left && !isChecked));

            return result == IrType.Bool && IsInteger(left) && left == right && !isChecked;
        }

        /// <summary><c>== !=</c>: two operands of the same type, whichever it is.</summary>
        [Verify]
        public static bool Equality(IrType result, IrType left, IrType right, bool isChecked)
        {
            Spec.Ensures((bool r) => r == (result == IrType.Bool && left == right && !isChecked));

            return result == IrType.Bool && left == right && !isChecked;
        }

        /// <summary><c>&amp;&amp; ||</c>: truth values only.</summary>
        [Verify]
        public static bool Logic(IrType result, IrType left, IrType right, bool isChecked)
        {
            Spec.Ensures((bool r) => r == (result == IrType.Bool && left == IrType.Bool && right == IrType.Bool && !isChecked));

            return result == IrType.Bool && left == IrType.Bool && right == IrType.Bool && !isChecked;
        }

        /// <summary><c>!</c>: a truth value, without overflow mode.</summary>
        [Verify]
        public static bool Negation(IrType result, IrType operand, bool isChecked)
        {
            Spec.Ensures((bool r) => r == (result == IrType.Bool && operand == IrType.Bool && !isChecked));

            return result == IrType.Bool && operand == IrType.Bool && !isChecked;
        }

        /// <summary>The unary <c>-</c>: C# has none for uint and ulong that keeps the type.</summary>
        [Verify]
        public static bool Minus(IrType result, IrType operand)
        {
            Spec.Ensures((bool r) => r == (result == operand && (result == IrType.Int32 || result == IrType.Int64)));

            return result is IrType.Int32 or IrType.Int64 && operand == result;
        }

        /// <summary><c>?:</c>: a truth value chooses between two values of the result type.</summary>
        [Verify]
        public static bool Conditional(IrType result, IrType condition, IrType whenTrue, IrType whenFalse)
        {
            Spec.Ensures((bool r) => r == (condition == IrType.Bool && whenTrue == result && whenFalse == result));

            return condition == IrType.Bool && whenTrue == result && whenFalse == result;
        }

        /// <summary>A widening keeps the number: every value of the operand is one of the result.</summary>
        [Verify]
        public static bool Widening(IrType result, IrType operand)
        {
            Spec.Ensures((bool r) => r == (result == IrType.Int64 && (operand == IrType.Int32 || operand == IrType.UInt32)));

            return result == IrType.Int64 && operand is IrType.Int32 or IrType.UInt32;
        }

        /// <summary>The widening of an unsigned number to an unsigned one.</summary>
        [Verify]
        public static bool UnsignedWidening(IrType result, IrType operand)
        {
            Spec.Ensures((bool r) => r == (result == IrType.UInt64 && operand == IrType.UInt32));

            return result == IrType.UInt64 && operand == IrType.UInt32;
        }

        /// <summary>
        /// Whether every value of one integer type is a value of the other, so that a conversion keeps the number. The types stand in pairs, signed
        /// before unsigned, from the narrowest on.
        /// </summary>
        [Verify]
        public static bool Keeps(IrNumber from, IrNumber to)
        {
            Spec.Requires(from >= IrNumber.SByte && from <= IrNumber.UInt64 && to >= IrNumber.SByte && to <= IrNumber.UInt64);
            Spec.Ensures((bool r) => r == ((int)from % 2 == (int)to % 2 ? (int)from <= (int)to : (int)from % 2 == 1 && (int)from / 2 < (int)to / 2));

            return from.IsSigned() == to.IsSigned() ? from.Bits() <= to.Bits() : to.IsSigned() && from.Bits() < to.Bits();
        }

        /// <summary>
        /// The operator that says the same with both operands exchanged. Anything but an ordering says the same as it is, or is no comparison.
        /// </summary>
        [Verify]
        public static IrOp Turned(IrOp op)
        {
            Spec.Ensures((IrOp r) => r == (op == IrOp.Lt ? IrOp.Gt : op == IrOp.Gt ? IrOp.Lt : op == IrOp.Le ? IrOp.Ge : op == IrOp.Ge ? IrOp.Le : op));

            return op switch { IrOp.Lt => IrOp.Gt, IrOp.Le => IrOp.Ge, IrOp.Gt => IrOp.Lt, IrOp.Ge => IrOp.Le, _ => op };
        }

        /// <summary>Whether <c>[Transition]</c> describes a finite workflow the cases strategy covers: 1 to 64 states and actions, and it starts in one of the states.</summary>
        [Verify]
        public static bool IsWorkflow(int states, int actions, int initial)
        {
            Spec.Ensures((bool r) => r == (states >= 1 && states <= 64 && actions >= 1 && actions <= 64 && initial >= 0 && initial < states));

            return states >= 1 && states <= MaxCases && actions >= 1 && actions <= MaxCases && initial >= 0 && initial < states;
        }

        /// <summary>
        /// Where Lean finds an argument at a loop: first the <paramref name="arguments"/> of the call, then the parameters as they are at the loop.
        /// The local variables come after both and are looked up by their slot.
        /// </summary>
        [Verify]
        public static int Position(int root, int arguments)
        {
            Spec.Requires(arguments >= 0 && arguments <= 1_000 && root >= 0 && root < 2_000);
            Spec.Ensures((int r) => r == (root < 1_000 ? root : checked(arguments + root - 1_000)));

            return root >= IrLoop.Current ? arguments + root - IrLoop.Current : root;
        }

        /// <summary>The largest number of states and of actions that are gone through one by one.</summary>
        internal const int MaxCases = 64;
    }
}
