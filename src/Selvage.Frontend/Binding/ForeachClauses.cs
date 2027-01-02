namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// The clauses of a <c>foreach</c> (ADR-80). Its two variables have no name in C#: what it goes through, and the number of entries it has gone through. The second is the parameter of the
    /// lambda of a clause. What holds in every <c>foreach</c> is added here: the number lies between 0 and the number of all entries, and the entries left get fewer.
    /// </summary>
    internal sealed partial class LoopTranslator
    {
        /// <summary>What stands for the entry of a pass in a <c>foreach</c>; null for any other loop. Before the first pass there is no entry.</summary>
        private IReadOnlyList<ILocalSymbol>? _variables;

        /// <summary>The variables without a name; none outside of a <c>foreach</c>.</summary>
        private string[] _hidden = [];

        /// <summary>The parameter of the clause that is being read.</summary>
        private IParameterSymbol? _position;

        /// <summary>Whether the loop goes through what the model has entries for: an array with one dimension, or a list, also behind an interface.</summary>
        private static bool IsCovered(SemanticModel model, CommonForEachStatementSyntax loop)
        {
            var type = model.GetTypeInfo(loop.Expression).Type;
            return type is IArrayTypeSymbol { IsSZArray: true }
                || type is INamedTypeSymbol { MetadataName: "List`1" or "IReadOnlyList`1", ContainingType: null } list
                && list.ContainingNamespace.ToDisplayString() == "System.Collections.Generic";
        }

        private static bool TakesPosition(SemanticModel model, InvocationExpressionSyntax clause)
            => model.GetSymbolInfo(clause).Symbol is IMethodSymbol { Parameters: { Length: 1 } parameters } && parameters[0].Type is INamedTypeSymbol { TypeArguments: { Length: 2 } };

        /// <summary>The two variables come first, so that whoever looks for their places knows where they are.</summary>
        private void Enter(SemanticModel model, CommonForEachStatementSyntax loop)
        {
            _variables = ((ILoopOperation)model.GetOperation(loop)!).Locals;
            _hidden = new[] { IrLoop.Entries, IrLoop.Position };
        }

        private IrExpr? TranslateClauseAt(IInvocationOperation clause)
        {
            _position = ((IAnonymousFunctionOperation)ContractBinder.Unwrap(clause.Arguments[0].Value)).Symbol.Parameters.FirstOrDefault();
            return TranslateLoopClause(clause);
        }

        private IrExpr Passed => Observe(IrObservation.Value(new IrPlace(IrLoop.Local + 1 + FirstRoot, [], true), IrType.Int32));

        private IrExpr All => Observe(IrObservation.Value(new IrPlace(IrLoop.Local, new[] { IrArray.Length }, false), IrType.Int32));

        /// <summary>An array that is null comes to the condition and throws there.</summary>
        private IrExpr Missing => Observe(IrObservation.IsNull(new IrPlace(IrLoop.Local, [], false)));

        private IrExpr Between()
            => IrExpr.Binary(IrOp.Or, IrType.Bool, false, Missing, IrExpr.Binary(IrOp.And, IrType.Bool, false, IrExpr.Binary(IrOp.Le, IrType.Bool, false, IrExpr.Int32(0), Passed), IrExpr.Binary(IrOp.Le, IrType.Bool, false, Passed, All)));

        private IrExpr Left() => IrExpr.Cond(IrType.Int64, Missing, IrExpr.Int64(0), IrExpr.Binary(IrOp.Sub, IrType.Int64, false, IrExpr.Widen(All), IrExpr.Widen(Passed)));

        private bool IsPosition(IOperation op) => op is IParameterReferenceOperation { Parameter: var p } && SymbolEqualityComparer.Default.Equals(p, _position);

        private bool IsEntry(IOperation op) => op is ILocalReferenceOperation { Local: var local } && _variables?.Contains(local, SymbolEqualityComparer.Default) == true;

        private IrExpr? RefuseEntry(IOperation op)
        {
            Unsupported(op.Syntax, Describe(op) + ", the entry of a pass; where the invariant holds there can be none, as before the first pass");
            return null;
        }
    }
}
