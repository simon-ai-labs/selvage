namespace Selvage.Frontend.Ir
{
    /// <summary>The types a contract computes in (spec/contract-ir-v1.md).</summary>
    public enum IrType
    {
        Bool,
        Int32,
        Int64,
        UInt32,
        UInt64,

        /// <summary><c>System.Numerics.BigInteger</c>: every integer, without a width (ADR-36).</summary>
        BigInteger,
        Single,
        Double,

        /// <summary><c>System.Decimal</c>, counted in units of 10^-28 (ADR-48).</summary>
        Decimal,
    }

    /// <summary>The integer type of a slot. A contract computes with one narrower than 32 bits as Int32, as C# does.</summary>
    public enum IrNumber
    {
        SByte,
        Byte,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Int64,
        UInt64,
    }

    public static class IrNumbers
    {
        /// <summary>The type in which a contract reads the number.</summary>
        [Verify]
        public static IrType Type(this IrNumber number)
        {
            Spec.Ensures((IrType r) => r == (number == IrNumber.UInt32 ? IrType.UInt32 : number == IrNumber.Int64 ? IrType.Int64 : number == IrNumber.UInt64 ? IrType.UInt64 : IrType.Int32));

            return number switch
            {
                IrNumber.UInt32 => IrType.UInt32,
                IrNumber.Int64 => IrType.Int64,
                IrNumber.UInt64 => IrType.UInt64,
                _ => IrType.Int32,
            };
        }

        /// <summary>The integer type that holds exactly the values of a contract type; null for a truth value.</summary>
        [Verify]
        public static IrNumber? Of(IrType type)
        {
            Spec.Throws<ArgumentOutOfRangeException>(type < IrType.Bool || type > IrType.UInt64);
            Spec.Ensures((IrNumber? r) => r.HasValue == (type != IrType.Bool));
            Spec.Ensures((IrNumber? r) => type == IrType.Bool || r.GetValueOrDefault() == (type == IrType.Int32 ? IrNumber.Int32 : type == IrType.Int64 ? IrNumber.Int64
                : type == IrType.UInt32 ? IrNumber.UInt32 : IrNumber.UInt64));

            switch (type)
            {
                case IrType.Bool: return null;
                case IrType.Int32: return IrNumber.Int32;
                case IrType.Int64: return IrNumber.Int64;
                case IrType.UInt32: return IrNumber.UInt32;
                case IrType.UInt64: return IrNumber.UInt64;
                default: throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        /// <summary>The width of the type.</summary>
        [Verify]
        public static int Bits(this IrNumber number)
        {
            Spec.Requires(number >= IrNumber.SByte && number <= IrNumber.UInt64);
            Spec.Ensures((int r) => r == (number == IrNumber.SByte || number == IrNumber.Byte ? 8 : number == IrNumber.Int16 || number == IrNumber.UInt16 ? 16
                : number == IrNumber.Int32 || number == IrNumber.UInt32 ? 32 : 64));

            return 8 << ((int)number / 2);
        }

        /// <summary>Whether the type has negative values.</summary>
        [Verify]
        public static bool IsSigned(this IrNumber number)
        {
            Spec.Requires(number >= IrNumber.SByte && number <= IrNumber.UInt64);
            Spec.Ensures((bool r) => r == (number == IrNumber.SByte || number == IrNumber.Int16 || number == IrNumber.Int32 || number == IrNumber.Int64));

            return (int)number % 2 == 0;
        }

        /// <summary>The smallest value of the type.</summary>
        public static BigInteger Min(this IrNumber number) => number.IsSigned() ? -(BigInteger.One << (number.Bits() - 1)) : BigInteger.Zero;

        /// <summary>The largest value of the type.</summary>
        public static BigInteger Max(this IrNumber number) => (BigInteger.One << (number.Bits() - (number.IsSigned() ? 1 : 0))) - 1;

        public static bool Contains(this IrNumber number, BigInteger value) => value >= number.Min() && value <= number.Max();

        /// <summary>The type name in a signature, for example <c>System.Byte</c>.</summary>
        public static string ClrName(this IrNumber number) => "System." + number;

        /// <summary>The integer type with this name in a signature, or null.</summary>
        public static IrNumber? Parse(string? clrName)
            => Enum.GetValues(typeof(IrNumber)).Cast<IrNumber>().Where(n => n.ClrName() == clrName).Select(n => (IrNumber?)n).FirstOrDefault();
    }

    public enum IrKind
    {
        Const,
        Param,
        Result,
        Unary,
        Binary,
        Cond,
        Widen,
        WidenUn,
        WidenBig,
        WidenDec,
    }

    public enum IrOp
    {
        None,
        Not,
        Neg,
        Add,
        Sub,
        Mul,
        Eq,
        Ne,
        Lt,
        Le,
        Gt,
        Ge,
        And,
        Or,
        Div,
        Rem,
        BitAnd,
        BitOr,
        BitXor,
        IsNaN,
    }

    /// <summary>
    /// A typed contract node. Immutable. Parameters are bound by their position,
    /// integers are encoded as a decimal string. Source positions are not part of the identity
    /// and are kept separately (<see cref="BoundRule.Sources"/>).
    /// </summary>
    public sealed class IrExpr
    {
        private IrExpr(IrKind kind, IrType type, IrOp op, bool isChecked, string? value, int index, IReadOnlyList<IrExpr> children)
        {
            Kind = kind; Type = type; Op = op; Checked = isChecked; Value = value; Index = index; Children = children;
        }

        public IrKind Kind { get; }
        public IrType Type { get; }
        public IrOp Op { get; }

        /// <summary>Overflow mode for add, sub and neg. Otherwise false.</summary>
        public bool Checked { get; }

        /// <summary>Constant: "true", "false" or a decimal integer.</summary>
        public string? Value { get; }

        /// <summary>For the number of a string: the text it stands for (ADR-21).</summary>
        public string? Text { get; private set; }

        /// <summary>Parameter position, starting at 0.</summary>
        public int Index { get; }

        public IReadOnlyList<IrExpr> Children { get; }

        private int _terms;

        /// <summary>
        /// How many terms it has when it is written out, at most the largest int. In memory the same part can stand at several places; here it counts at each of them. Worked out when it is asked for the first
        /// time, and no part of the JSON.
        /// </summary>
        public int Terms => _terms > 0 ? _terms : _terms = (int)System.Math.Min(int.MaxValue, 1 + Children.Sum(c => (long)c.Terms));

        private static readonly IrExpr[] None = new IrExpr[0];

        public static IrExpr Const(IrType type, string value) => new IrExpr(IrKind.Const, type, IrOp.None, false, value, -1, None);
        public static IrExpr Bool(bool value) => Const(IrType.Bool, value ? "true" : "false");
        public static IrExpr Int32(int value) => Const(IrType.Int32, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public static IrExpr Int64(long value) => Const(IrType.Int64, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public static IrExpr Literal(string text) => new IrExpr(IrKind.Const, IrType.Int64, IrOp.None, false, IrText.Number(text).ToString(System.Globalization.CultureInfo.InvariantCulture), -1, None) { Text = text };
        public static IrExpr Param(int index, IrType type) => new IrExpr(IrKind.Param, type, IrOp.None, false, null, index, None);
        public static IrExpr Result(IrType type) => new IrExpr(IrKind.Result, type, IrOp.None, false, null, -1, None);

        [Verify]
        public static IrExpr Unary(IrOp op, IrType type, bool isChecked, IrExpr operand)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.Unary && r.Type == type && r.Op == op && r.Checked == isChecked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.Unary, type, op, isChecked, null, -1, new[] { operand });
        }

        [Verify]
        public static IrExpr Binary(IrOp op, IrType type, bool isChecked, IrExpr left, IrExpr right)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.Binary && r.Type == type && r.Op == op && r.Checked == isChecked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.Binary, type, op, isChecked, null, -1, new[] { left, right });
        }

        [Verify]
        public static IrExpr Cond(IrType type, IrExpr condition, IrExpr whenTrue, IrExpr whenFalse)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.Cond && r.Type == type && r.Op == IrOp.None && !r.Checked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.Cond, type, IrOp.None, false, null, -1, new[] { condition, whenTrue, whenFalse });
        }

        /// <summary>The same number as an Int64, from Int32 or UInt32.</summary>
        [Verify]
        public static IrExpr Widen(IrExpr operand)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.Widen && r.Type == IrType.Int64 && r.Op == IrOp.None && !r.Checked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.Widen, IrType.Int64, IrOp.None, false, null, -1, new[] { operand });
        }

        /// <summary>The same number as a UInt64, from UInt32.</summary>
        [Verify]
        public static IrExpr WidenUn(IrExpr operand)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.WidenUn && r.Type == IrType.UInt64 && r.Op == IrOp.None && !r.Checked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.WidenUn, IrType.UInt64, IrOp.None, false, null, -1, new[] { operand });
        }

        /// <summary>The same number as a BigInteger, from Int32 or Int64.</summary>
        [Verify]
        public static IrExpr WidenBig(IrExpr operand)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.WidenBig && r.Type == IrType.BigInteger && r.Op == IrOp.None && !r.Checked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.WidenBig, IrType.BigInteger, IrOp.None, false, null, -1, new[] { operand });
        }

        /// <summary>The same number as a Decimal, from Int32 or Int64.</summary>
        [Verify]
        public static IrExpr WidenDec(IrExpr operand)
        {
            Spec.Ensures((IrExpr r) => r != null && r.Kind == IrKind.WidenDec && r.Type == IrType.Decimal && r.Op == IrOp.None && !r.Checked && r.Value == null && r.Text == null && r.Index == -1);

            return new IrExpr(IrKind.WidenDec, IrType.Decimal, IrOp.None, false, null, -1, new[] { operand });
        }

        /// <summary>The parameters it reads, in the order in which they first occur.</summary>
        internal void Inputs(List<int> found)
        {
            if (Kind == IrKind.Param && !found.Contains(Index))
            {
                found.Add(Index);
            }

            foreach (var child in Children)
            {
                child.Inputs(found);
            }
        }

        /// <summary>The same expression where a parameter stands at the position it has in the list.</summary>
        internal IrExpr Renumbered(List<int> inputs)
            => new IrExpr(Kind, Type, Op, Checked, Value, Kind == IrKind.Param ? inputs.IndexOf(Index) : Index, Children.Select(c => c.Renumbered(inputs)).ToList()) { Text = Text };

        /// <summary>Whether a BigInteger or a decimal takes part in it. The model of a single method (ADR-04) has none.</summary>
        public bool HasExact => Type is IrType.BigInteger or IrType.Decimal || Children.Any(c => c.HasExact);

        /// <summary>Whether both are written the same way.</summary>
        public bool IsSame(IrExpr other) => Kind == other.Kind && Type == other.Type && Op == other.Op && Checked == other.Checked && Value == other.Value && Index == other.Index
            && Children.Count == other.Children.Count && Children.Zip(other.Children, (a, b) => a.IsSame(b)).All(x => x);
    }

    /// <summary>Canonical target method of a rule.</summary>
    public sealed class IrTarget
    {
        /// <param name="parameterNames">Type names in the signature where they differ from the integer behind them (enums).</param>
        /// <param name="returnName">The same for the return type.</param>
        public IrTarget(string assembly, string declaringType, string method, IReadOnlyList<IrType> parameters, IrType returns,
            IReadOnlyList<string>? parameterNames = null, string? returnName = null)
            : this(assembly, declaringType, method, false, parameters.Select((p, i) => IrSlot.Of(p, parameterNames?[i])).ToList(), IrSlot.Of(returns, returnName))
        {
        }

        /// <param name="parameters">The declared parameters, without <c>this</c>.</param>
        public IrTarget(string assembly, string declaringType, string method, bool isInstance, IReadOnlyList<IrSlot> parameters, IrSlot result)
        {
            Assembly = assembly; DeclaringType = declaringType; Method = method; IsInstance = isInstance; Declared = parameters; Result = result;
            Arguments = isInstance ? new[] { IrSlot.Class(declaringType) }.Concat(parameters).ToList() : parameters;
        }

        public string Assembly { get; }

        /// <summary>Fully qualified type name in metadata form, nested types with '/'.</summary>
        public string DeclaringType { get; }
        public string Method { get; }
        public bool IsInstance { get; }

        /// <summary>The declared parameters, without <c>this</c>.</summary>
        public IReadOnlyList<IrSlot> Declared { get; }

        /// <summary>What a call passes: for an instance method <c>this</c> first.</summary>
        public IReadOnlyList<IrSlot> Arguments { get; }
        public IrSlot Result { get; }

        /// <summary>True for a static method on scalar values alone. Only then <see cref="Parameters"/> and <see cref="Returns"/> exist.</summary>
        public bool IsScalar => !IsInstance && Result.Scalar != null && Declared.All(p => p.Scalar != null);

        public IReadOnlyList<IrType> Parameters => Declared.Select(p => p.Scalar ?? throw new InvalidOperationException(p.Name + " is not a value type.")).ToList();
        public IrType Returns
        {
            [Verify]
            get
            {
                Spec.Requires(Result != null);
                Spec.Throws<InvalidOperationException>(Result.Scalar == null);
                Spec.Ensures((IrType r) => Result.Scalar == r);

                return Result.Scalar ?? throw new InvalidOperationException(Result.Name + " is not a value type.");
            }
        }

        /// <summary>Canonical signature, for example <c>System.Int64 N.T::M(System.Int64)</c>.</summary>
        public string Signature => Result.Name + " " + DeclaringType + "::" + Method + "(" + string.Join(",", Declared.Select(p => p.Name)) + ")";

        public static string ClrName(IrType type) => type == IrType.BigInteger ? "System.Numerics.BigInteger"
            : type is IrType.Single or IrType.Double or IrType.Decimal ? "System." + type : IrNumbers.Of(type)?.ClrName() ?? "System.Boolean";
    }

    /// <summary>One <c>Spec.Throws</c>: the exact type, and when it is thrown, in terms of the values before the call.</summary>
    public sealed class IrThrow
    {
        public IrThrow(string exception, IrExpr condition)
        {
            Exception = exception; Condition = condition;
        }

        /// <summary>The full name of the type, one of <see cref="IrExceptions.Known"/>.</summary>
        public string Exception { get; }
        public IrExpr Condition { get; }
    }

    /// <summary>The exceptions of .NET that the model tells apart (<c>Selvage.Program.Exn</c>).</summary>
    public static class IrExceptions
    {
        public static readonly IReadOnlyList<string> Known = new[]
        {
            "System.OverflowException", "System.NullReferenceException", "System.DivideByZeroException", "System.ArgumentException", "System.ArgumentNullException",
            "System.ArgumentOutOfRangeException", "System.InvalidOperationException", "System.NotSupportedException", "System.NotImplementedException",
            "System.ArithmeticException", "System.FormatException", "System.IndexOutOfRangeException",
        };
    }

    /// <summary>A bound rule in contract representation version 1.</summary>
    public sealed class IrRule
    {
        public const string Schema = "selvage.contract-ir/1";

        public IrRule(string id, IrTarget target, IrExpr? requires, IrExpr ensures, IReadOnlyList<IrObservation>? observations = null, IReadOnlyList<IrThrow>? throws = null,
            IReadOnlyList<IrStorage>? storage = null)
        {
            Id = id; Target = target; Requires = requires; Ensures = ensures; Observations = observations; Throws = throws ?? new IrThrow[0];
            Storage = storage ?? new IrStorage[0];
        }

        public string Id { get; }
        public IrTarget Target { get; }

        /// <summary>Complete instance layouts required by structural comparisons only.</summary>
        public IReadOnlyList<IrStorage> Storage { get; }

        /// <summary>Precondition, or null for true.</summary>
        public IrExpr? Requires { get; }
        public IrExpr Ensures { get; }

        /// <summary>The precondition alone, with nothing but what it reads: what a call of the method has to satisfy (ADR-46). At the entry there is no result yet.</summary>
        public IrRule Entry()
        {
            var condition = Requires ?? IrExpr.Bool(true);
            if (Observations is not { } all)
            {
                return new IrRule(Id, Target, condition, IrExpr.Bool(true), storage: Storage);
            }

            var read = new List<int>();
            condition.Inputs(read);
            return new IrRule(Id, Target, condition.Renumbered(read), IrExpr.Bool(true), read.Select(i => all[i]).ToList(), storage: Storage);
        }

        /// <summary>The exceptions the rule asks for. Where none of the conditions holds, the method returns.</summary>
        public IReadOnlyList<IrThrow> Throws { get; }

        /// <summary>For a rule about objects: what its parameter nodes read. Null for a rule on values alone, where they are the parameters.</summary>
        public IReadOnlyList<IrObservation>? Observations { get; }

        /// <summary>Whether the method or a clause calculates with <c>BigInteger</c> or <c>decimal</c>, which only the model of programs has (ADR-36, ADR-48).</summary>
        public bool HasExact => Target.Declared.Append(Target.Result).Any(s => s.Scalar is IrType.BigInteger or IrType.Decimal)
            || Throws.Select(t => t.Condition).Append(Ensures).Append(Requires ?? Ensures).Any(e => e.HasExact);

        /// <summary>The types of the parameter nodes.</summary>
        public IReadOnlyList<IrType> Inputs => Observations?.Select(o => o.Type).ToList() ?? Target.Parameters;

        /// <summary>The observations, also for a rule on values alone: there each parameter is one.</summary>
        public IReadOnlyList<IrObservation> Observed
            => Observations ?? Target.Parameters.Select((p, i) => IrObservation.Value(new IrPlace(i, new IrField[0], true), p)).ToList();
    }
}
