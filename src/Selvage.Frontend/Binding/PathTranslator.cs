using System.Collections.Generic;
using System.Linq;
using Selvage.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// Expresses what the code of a method reads through the values before the call, statement after statement. Whatever it cannot
    /// follow is unknown from there on and never replaced by an older value.
    /// </summary>
    internal sealed class PathTranslator : ObjectTranslator
    {
        private readonly IrTarget _entry;
        private readonly IMethodSymbol _owner;

        /// <summary>Local variables and changed parameters; null for an unknown value.</summary>
        private readonly Dictionary<ISymbol, IrExpr?> _values = new Dictionary<ISymbol, IrExpr?>(SymbolEqualityComparer.Default);

        /// <summary>Variables that a lambda or a local function assigns. When it runs is not followed.</summary>
        private readonly HashSet<ISymbol> _captured;

        /// <summary>A field may have another value than before the call.</summary>
        private bool _changed;

        public PathTranslator(IrRule rule, IMethodSymbol method, IOperation body)
            : base(rule.Target, method, rule.Observed)
        {
            _entry = rule.Target;
            _owner = method;
            _captured = new HashSet<ISymbol>(body.Descendants().Where(o => o is IAnonymousFunctionOperation || o is ILocalFunctionOperation).SelectMany(o => o.Descendants()).SelectMany(Assigned),
                SymbolEqualityComparer.Default);
            foreach (var variable in _captured)
            {
                _values[variable] = null;
            }
        }

        private PathTranslator(PathTranslator other)
            : base(other._entry, other._owner, other.Observations)
        {
            _entry = other._entry;
            _owner = other._owner;
            _captured = other._captured;
            _changed = other._changed;
            foreach (var value in other._values)
            {
                _values.Add(value.Key, value.Value);
            }
        }

        public PathTranslator Copy() => new PathTranslator(this);

        /// <summary>The value of an expression, or null if it cannot be expressed.</summary>
        public IrExpr? Read(IOperation operation) => Translate(operation);

        /// <summary>Follows a statement that does not branch.</summary>
        public void Run(IOperation statement)
        {
            if (statement is IExpressionStatementOperation { Operation: ISimpleAssignmentOperation { Target: var target } assignment } && Variable(target) is { } assigned)
            {
                var value = Read(assignment.Value);
                Forget(statement);
                Set(assigned, value);
                return;
            }

            Forget(statement);
            if (statement is IVariableDeclarationGroupOperation declarations)
            {
                foreach (var variable in declarations.Declarations.SelectMany(d => d.Declarators))
                {
                    Set(variable.Symbol, variable.Initializer is { } initializer ? Read(initializer.Value) : null);
                }
            }
        }

        private void Set(ISymbol variable, IrExpr? value) => _values[variable] = _captured.Contains(variable) ? null : value;

        /// <summary>Drops what the statement can change.</summary>
        private void Forget(IOperation statement)
        {
            foreach (var operation in statement.DescendantsAndSelf())
            {
                foreach (var variable in Assigned(operation))
                {
                    _values[variable] = null;
                }

                _changed |= operation is IInvocationOperation || operation is IObjectCreationOperation
                    || (operation is IPropertyReferenceOperation property && Stored(property.Property) is null)
                    || (Target(operation) is { } target && Variable(target) is null);
            }
        }

        private static IOperation? Target(IOperation operation)
            => operation is IAssignmentOperation assignment ? assignment.Target : (operation as IIncrementOrDecrementOperation)?.Target;

        /// <summary>The variables an operation can assign: those in its target, and those it passes by reference.</summary>
        internal static IEnumerable<ISymbol> Assigned(IOperation operation)
            => (Target(operation) ?? (operation is IArgumentOperation { Parameter: { RefKind: not RefKind.None } } argument ? argument.Value : null))
                ?.DescendantsAndSelf().Select(Variable).OfType<ISymbol>() ?? Enumerable.Empty<ISymbol>();

        private static ISymbol? Variable(IOperation operation)
            => operation is ILocalReferenceOperation local ? local.Local : (operation as IParameterReferenceOperation)?.Parameter;

        protected override IrExpr? Translate(IOperation op)
            => Variable(op) is { } variable && _values.TryGetValue(variable, out var value) ? value : base.Translate(op);

        protected override IrPlace? PlaceOf(IOperation op)
            => (op is IMemberReferenceOperation && _changed) || (Variable(op) is { } variable && _values.ContainsKey(variable)) ? null : base.PlaceOf(op);
    }
}
