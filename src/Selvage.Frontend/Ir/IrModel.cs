using System;
using System.Collections.Generic;
using System.Linq;

namespace Selvage.Frontend.Ir
{
    /// <summary>Scalar types of the first profile (spec/contract-ir-v1.md).</summary>
    public enum IrType
    {
        Bool,
        Int32,
        Int64,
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

        /// <summary>Parameter position, starting at 0.</summary>
        public int Index { get; }

        public IReadOnlyList<IrExpr> Children { get; }

        private static readonly IrExpr[] None = new IrExpr[0];

        public static IrExpr Const(IrType type, string value) => new IrExpr(IrKind.Const, type, IrOp.None, false, value, -1, None);
        public static IrExpr Bool(bool value) => Const(IrType.Bool, value ? "true" : "false");
        public static IrExpr Int32(int value) => Const(IrType.Int32, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public static IrExpr Int64(long value) => Const(IrType.Int64, value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        public static IrExpr Param(int index, IrType type) => new IrExpr(IrKind.Param, type, IrOp.None, false, null, index, None);
        public static IrExpr Result(IrType type) => new IrExpr(IrKind.Result, type, IrOp.None, false, null, -1, None);
        public static IrExpr Unary(IrOp op, IrType type, bool isChecked, IrExpr operand) => new IrExpr(IrKind.Unary, type, op, isChecked, null, -1, new[] { operand });
        public static IrExpr Binary(IrOp op, IrType type, bool isChecked, IrExpr left, IrExpr right) => new IrExpr(IrKind.Binary, type, op, isChecked, null, -1, new[] { left, right });
        public static IrExpr Cond(IrType type, IrExpr condition, IrExpr whenTrue, IrExpr whenFalse) => new IrExpr(IrKind.Cond, type, IrOp.None, false, null, -1, new[] { condition, whenTrue, whenFalse });
        public static IrExpr Widen(IrExpr operand) => new IrExpr(IrKind.Widen, IrType.Int64, IrOp.None, false, null, -1, new[] { operand });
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

        /// <summary>True for a static method on integers and truth values alone. Only then <see cref="Parameters"/> and <see cref="Returns"/> exist.</summary>
        public bool IsScalar => !IsInstance && Result.Scalar != null && Declared.All(p => p.Scalar != null);

        public IReadOnlyList<IrType> Parameters => Declared.Select(p => p.Scalar ?? throw new InvalidOperationException(p.Name + " is not a value type.")).ToList();
        public IrType Returns => Result.Scalar ?? throw new InvalidOperationException(Result.Name + " is not a value type.");

        /// <summary>Canonical signature, for example <c>System.Int64 N.T::M(System.Int64)</c>.</summary>
        public string Signature => Result.Name + " " + DeclaringType + "::" + Method + "(" + string.Join(",", Declared.Select(p => p.Name)) + ")";

        public static string ClrName(IrType type)
        {
            switch (type)
            {
                case IrType.Bool: return "System.Boolean";
                case IrType.Int32: return "System.Int32";
                case IrType.Int64: return "System.Int64";
                default: throw new ArgumentOutOfRangeException(nameof(type));
            }
        }
    }

    /// <summary>A bound rule in contract representation version 1.</summary>
    public sealed class IrRule
    {
        public const string Schema = "selvage.contract-ir/1";

        public IrRule(string id, IrTarget target, IrExpr? requires, IrExpr ensures, IReadOnlyList<IrObservation>? observations = null,
            IReadOnlyList<IrStorage>? storage = null)
        {
            Id = id; Target = target; Requires = requires; Ensures = ensures; Observations = observations;
            Storage = storage ?? new IrStorage[0];
        }

        public string Id { get; }
        public IrTarget Target { get; }

        /// <summary>Complete instance layouts required by structural comparisons only.</summary>
        public IReadOnlyList<IrStorage> Storage { get; }

        /// <summary>Precondition, or null for true.</summary>
        public IrExpr? Requires { get; }
        public IrExpr Ensures { get; }

        /// <summary>For a rule about objects: what its parameter nodes read. Null for a rule on values alone, where they are the parameters.</summary>
        public IReadOnlyList<IrObservation>? Observations { get; }

        /// <summary>The types of the parameter nodes.</summary>
        public IReadOnlyList<IrType> Inputs => Observations?.Select(o => o.Type).ToList() ?? Target.Parameters;

        /// <summary>The observations, also for a rule on values alone: there each parameter is one.</summary>
        public IReadOnlyList<IrObservation> Observed
            => Observations ?? Target.Parameters.Select((p, i) => IrObservation.Value(new IrPlace(i, new IrField[0], true), p)).ToList();
    }
}
