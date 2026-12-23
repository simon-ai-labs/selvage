using System.Collections.Generic;
using System.Linq;
using Selvage.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// Translates the clauses of a rule about objects. In addition to the language of values it reads fields and
    /// automatic properties of <c>this</c>, of parameters and of the result, compares references and knows
    /// <c>Spec.Old</c>. Every place read becomes an observation, and the expression refers to its position.
    /// </summary>
    internal partial class ObjectTranslator : ExpressionTranslator
    {
        private readonly IMethodSymbol _method;
        private List<IrObservation> _observations = new List<IrObservation>();
        private Dictionary<IrObservation, int> _indices = new Dictionary<IrObservation, int>();
        private IParameterSymbol? _result;
        private bool _ensures;
        private bool _old;

        public ObjectTranslator(string rule, IrTarget target, IMethodSymbol method, System.Action<Diagnostic> report)
            : base(rule, target, report)
        {
            _method = method;
        }

        /// <summary>For code of the method in place of a clause: it reads the values before the call, and the given observations keep their positions.</summary>
        protected ObjectTranslator(IrTarget target, IMethodSymbol method, IEnumerable<IrObservation> observations)
            : this(method.Name, target, method, _ => { })
        {
            _old = true;
            foreach (var observation in observations)
            {
                Observe(observation);
            }
        }

        public IReadOnlyList<IrObservation> Observations => _observations;

        public void ObserveParameters()
        {
            for (var i = 0; i < _target.Parameters.Count; i++)
            {
                Observe(IrObservation.Value(new IrPlace(i, new IrField[0], true), _target.Parameters[i]));
            }
        }

        /// <summary>Whether what is being read lies in <c>Spec.Old</c>.</summary>
        protected bool ReadsOld => _old;

        protected int Argument(IParameterSymbol parameter) => parameter.Ordinal + (_target.IsInstance ? 1 : 0);

        /// <summary>The value of a clause at a loop, or <c>null</c> after a diagnostic. It may name the values before the call.</summary>
        protected IrExpr? TranslateLoopClause(IInvocationOperation clause)
        {
            _ensures = true;
            _old = false;
            return Translate(((IReturnOperation)((IAnonymousFunctionOperation)ContractBinder.Unwrap(clause.Arguments[0].Value)).Body.Operations[0]).ReturnedValue!);
        }

        /// <summary>The condition of a Spec call, or <c>null</c> after a diagnostic.</summary>
        public IrExpr? TranslateClause(IOperation? operation)
        {
            if (!(operation is IInvocationOperation clause))
            {
                // With a dynamic argument the call itself is bound only at run time.
                _report(Diagnostic.Create(SelDiagnostics.Dynamic, ((InvocationExpressionSyntax)operation!.Syntax).ArgumentList.Arguments[0].GetLocation(), _rule));
                return null;
            }

            _ensures = clause.TargetMethod.Name == "Ensures";
            _old = !_ensures;
            var argument = ContractBinder.Unwrap(clause.Arguments[0].Value);
            if (argument is IAnonymousFunctionOperation lambda)
            {
                _result = lambda.Symbol.Parameters.FirstOrDefault();
                argument = ((IReturnOperation)lambda.Body.Operations[0]).ReturnedValue!;
            }

            return Translate(argument);
        }

        protected override IrExpr? Translate(IOperation op)
        {
            switch (op)
            {
                case IInvocationOperation call when IsMarker(call, "SameValues"):
                    return SameValues(call);

                case IInvocationOperation call when IsOld(call):
                    return Old(call, () => Translate(call.Arguments[0].Value));

                case IInvocationOperation { TargetMethod: { Name: "ReferenceEquals", ContainingType: { SpecialType: SpecialType.System_Object } } } call:
                    return Compare(call.Arguments[0].Value, call.Arguments[1].Value, false);

                case IIsPatternOperation { Pattern: IConstantPatternOperation pattern } test when IsNull(pattern.Value):
                    return Compare(test.Value, pattern.Value, false);

                case IIsPatternOperation { Pattern: INegatedPatternOperation { Pattern: IConstantPatternOperation pattern } } test when IsNull(pattern.Value):
                    return Compare(test.Value, pattern.Value, true);

                case IBinaryOperation { OperatorMethod: null, OperatorKind: BinaryOperatorKind.Equals } equal when IsReference(equal.LeftOperand) || IsReference(equal.RightOperand):
                    return Compare(equal.LeftOperand, equal.RightOperand, false);

                case IBinaryOperation { OperatorMethod: null, OperatorKind: BinaryOperatorKind.NotEquals } different when IsReference(different.LeftOperand) || IsReference(different.RightOperand):
                    return Compare(different.LeftOperand, different.RightOperand, true);

                case IBinaryOperation { OperatorMethod: { } comparison } binary when IsRecordComparison(comparison) && (IsNull(binary.LeftOperand) || IsNull(binary.RightOperand)):
                    return Compare(binary.LeftOperand, binary.RightOperand, binary.OperatorKind == BinaryOperatorKind.NotEquals);

                case IParameterReferenceOperation _:
                case IFieldReferenceOperation { ConstantValue: { HasValue: false } }:
                case IPropertyReferenceOperation { ConstantValue: { HasValue: false } }:
                case IInstanceReferenceOperation _:
                    if (op is IParameterReferenceOperation { Parameter: var p } && SymbolEqualityComparer.Default.Equals(p, _result) && _target.Result.Scalar is { } returned)
                    {
                        if (_old)
                        {
                            Unsupported(op.Syntax, "Spec.Old of the result, which does not exist before the call");
                            return null;
                        }

                        return IrExpr.Result(returned);
                    }

                    if (PlaceOf(op) is not { } place)
                    {
                        return null;
                    }

                    if (ContractBinder.MapType(op.Type) is { } type)
                    {
                        return Observe(IrObservation.Value(place, type));
                    }

                    Unsupported(op.Syntax, "a reference as a value: " + Describe(op));
                    return null;

                default:
                    return base.Translate(op);
            }
        }

        private static bool IsOld(IInvocationOperation call) => IsMarker(call, "Old");

        private static bool IsMarker(IInvocationOperation call, string name)
            => call.TargetMethod.Name == name && call.TargetMethod.ContainingType is { Name: "Spec" } type
                && type.ContainingNamespace?.ToDisplayString() == "Selvage" && type.ContainingAssembly?.Name == "Selvage.Contracts";

        private T? Old<T>(IInvocationOperation call, System.Func<T?> read)
            where T : class
        {
            if (!_ensures)
            {
                _report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.Syntax.GetLocation(), _rule, "Spec.Old belongs in Spec.Ensures; a precondition always reads the values before the call"));
                return null;
            }

            var before = _old;
            _old = true;
            var value = read();
            _old = before;
            return value;
        }

        /// <summary>
        /// The <c>==</c> or <c>!=</c> that the compiler writes for a record. Compared with null it is the test of the reference;
        /// between two objects it compares the content, which is not part of the language.
        /// </summary>
        private static bool IsRecordComparison(IMethodSymbol comparison)
            => comparison.IsImplicitlyDeclared && comparison.ContainingType is { IsRecord: true } record
                && record.GetMembers("Equals").OfType<IMethodSymbol>().All(m => m.IsImplicitlyDeclared);

        private static bool IsNull(IOperation op)
            => ContractBinder.Unwrap(op) is var value && (value is IConversionOperation conversion ? IsNull(conversion.Operand) : value.ConstantValue is { HasValue: true, Value: null });

        private static bool IsReference(IOperation op) => ContractBinder.MapType(op.Type) is null && op.Type?.TypeKind != TypeKind.Dynamic;

        private IrExpr? Compare(IOperation left, IOperation right, bool negate)
        {
            if (IsNull(left))
            {
                (left, right) = (right, left);
            }

            var first = PlaceOf(left);
            IrExpr? equal = null;
            if (IsNull(right))
            {
                equal = first is null ? null : Observe(IrObservation.IsNull(first));
            }
            else if (PlaceOf(right) is { } second && first != null)
            {
                equal = Observe(IrObservation.Same(first, second));
            }

            return equal is null ? null : negate ? IrExpr.Unary(IrOp.Not, IrType.Bool, false, equal) : equal;
        }

        protected IrExpr Observe(IrObservation observation)
        {
            if (!_indices.TryGetValue(observation, out var index))
            {
                index = _observations.Count;
                _indices.Add(observation, index);
                _observations.Add(observation);
            }

            return IrExpr.Param(index, observation.Type);
        }

        /// <summary>The place an expression names, or <c>null</c> after a diagnostic.</summary>
        protected virtual IrPlace? PlaceOf(IOperation op)
        {
            switch (op)
            {
                case IParenthesizedOperation parenthesized:
                    return PlaceOf(parenthesized.Operand);

                case IConversionOperation { OperatorMethod: null, Conversion: { IsReference: true, IsImplicit: true } } widening:
                    return PlaceOf(widening.Operand);

                case IInvocationOperation call when IsOld(call):
                    return Old(call, () => PlaceOf(call.Arguments[0].Value));

                case IInstanceReferenceOperation { ReferenceKind: InstanceReferenceKind.ContainingTypeInstance }:
                    return Root(op, 0);

                case IParameterReferenceOperation { Parameter: var parameter }:
                    if (SymbolEqualityComparer.Default.Equals(parameter, _result))
                    {
                        if (_old)
                        {
                            Unsupported(op.Syntax, "Spec.Old of the result, which does not exist before the call");
                            return null;
                        }

                        return Root(op, IrPlace.ResultRoot);
                    }

                    // A parameter of a primary constructor lives in a field that has no name in C#.
                    if (!SymbolEqualityComparer.Default.Equals(parameter.ContainingSymbol, _method))
                    {
                        _report(Diagnostic.Create(SelDiagnostics.Capture, op.Syntax.GetLocation(), _rule, parameter.Name));
                        return null;
                    }

                    return Root(op, Argument(parameter));

                case IFieldReferenceOperation { Instance: { } owner, Field: var field }:
                    return Along(op, owner, field);

                case IPropertyReferenceOperation { Instance: { } owner, Property: var property }:
                    if (Stored(property) is { } backing)
                    {
                        return Along(op, owner, backing);
                    }

                    _report(Diagnostic.Create(SelDiagnostics.UnknownCall, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                    return null;

                case IFieldReferenceOperation _:
                    _report(Diagnostic.Create(SelDiagnostics.Capture, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                    return null;

                case IInvocationOperation _:
                case IPropertyReferenceOperation _:
                case IObjectCreationOperation _:
                    _report(Diagnostic.Create(SelDiagnostics.UnknownCall, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                    return null;

                default:
                    Unsupported(op.Syntax, Describe(op));
                    return null;
            }
        }

        /// <summary>An argument or the result itself. What is passed does not change, so there is no other value of it before the call.</summary>
        private IrPlace? Root(IOperation op, int root)
        {
            var slot = root == IrPlace.ResultRoot ? _target.Result : _target.Arguments[root];
            if (slot.Scalar is null && slot.Element is null && !ContractBinder.IsObjectClass(op.Type, _method.ContainingAssembly))
            {
                Unsupported(op.Syntax, Describe(op));
                return null;
            }

            return new IrPlace(root, new IrField[0], root != IrPlace.ResultRoot);
        }

        private IrPlace? Along(IOperation op, IOperation owner, IFieldSymbol field)
        {
            while (owner is IParenthesizedOperation parenthesized)
            {
                owner = parenthesized.Operand;
            }

            if (owner is IInvocationOperation call && IsOld(call))
            {
                Unsupported(op.Syntax, "a field after Spec.Old; write Spec.Old around the whole access");
                return null;
            }

            if (PlaceOf(owner) is not { } place)
            {
                return null;
            }

            if (!ContractBinder.IsObjectClass(field.ContainingType, _method.ContainingAssembly) || field.RefKind != RefKind.None
                || ContractBinder.Outside("", field.Type, _method, true) != null)
            {
                Unsupported(op.Syntax, Describe(op) + " of type " + field.Type.ToDisplayString());
                return null;
            }

            return new IrPlace(place.Root, place.Fields.Concat(new[] { new IrField(ContractBinder.MetadataName(field.ContainingType), field.MetadataName) }).ToList(), _old);
        }

        /// <summary>
        /// The field a property reads: the hidden one of an automatic property, or the one its getter names and does nothing else.
        /// <c>null</c> for a property with other code, and for a virtual one, which a derived class can replace.
        /// </summary>
        internal static IFieldSymbol? Stored(IPropertySymbol property)
        {
            if (property.IsStatic || property.IsVirtual || property.IsAbstract || property.IsOverride || property.IsIndexer)
            {
                return null;
            }

            switch (property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax())
            {
                case PropertyDeclarationSyntax { ExpressionBody: { } arrow }:
                    return Named(property, arrow.Expression);

                case PropertyDeclarationSyntax { AccessorList: { } list } when list.Accessors.FirstOrDefault(a => a.Keyword.ValueText == "get") is { } getter
                    && (getter.Body != null || getter.ExpressionBody != null):
                    return Named(property, getter.ExpressionBody?.Expression
                        ?? (getter.Body!.Statements.Count == 1 && getter.Body.Statements[0] is ReturnStatementSyntax { Expression: { } returned } ? returned : null));

                // A property of a primary constructor of a record is declared by the parameter itself.
                default:
                    return property.ContainingType.GetMembers().OfType<IFieldSymbol>().FirstOrDefault(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property));
            }
        }

        /// <summary>
        /// The instance field that <c>_name</c> or <c>this._name</c> means in this getter. No local name can hide it. A private field of a base
        /// class is not what the name means, and a field of another type is converted on the way.
        /// </summary>
        private static IFieldSymbol? Named(IPropertySymbol property, ExpressionSyntax? expression)
        {
            var name = (expression is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax _ } access ? access.Name : expression) as IdentifierNameSyntax;
            for (var at = property.ContainingType; name != null && at != null; at = at.BaseType)
            {
                if (at.GetMembers(name.Identifier.ValueText) is { Length: > 0 } members)
                {
                    return members[0] is IFieldSymbol { IsStatic: false, IsConst: false } field && SymbolEqualityComparer.Default.Equals(field.Type, property.Type)
                        && (field.DeclaredAccessibility != Accessibility.Private || SymbolEqualityComparer.Default.Equals(at, property.ContainingType)) ? field : null;
                }
            }

            return null;
        }
    }
}
