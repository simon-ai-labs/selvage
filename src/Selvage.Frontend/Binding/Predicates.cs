namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// <c>xs.All(x => …)</c> and <c>xs.Any(x => …)</c> in a clause (ADR-63). The comparison of ADR-10 has the meaning already: <c>xs</c> compared with itself, where two entries count as the same if the first one
    /// meets the condition, is true exactly if all entries meet it.
    /// </summary>
    internal partial class ObjectTranslator
    {
        private IParameterSymbol? _entry;

        private static bool IsPredicate(IMethodSymbol method) => method is { Name: "All" or "Any", IsStatic: true, Parameters: { Length: 2 } }
            && ContractBinder.MetadataName(method.ContainingType) == "System.Linq.Enumerable" && method.ContainingAssembly.Name == "System.Linq";

        private IrExpr? OfEntries(IInvocationOperation call)
        {
            var isAny = call.TargetMethod.Name == "Any";
            if (_entry != null)
            {
                Unsupported(call.Syntax, "a condition for the entries of an array or a list inside of another one");
                return null;
            }

            var operand = call.Arguments[0].Value;
            while (operand is IParenthesizedOperation or IConversionOperation { OperatorMethod: null, Conversion: { IsReference: true, IsImplicit: true } })
            {
                operand = operand is IConversionOperation widening ? widening.Operand : ((IParenthesizedOperation)operand).Operand;
            }

            if (ContractBinder.Unwrap(call.Arguments[1].Value) is not IAnonymousFunctionOperation { Symbol: { Parameters: { Length: 1 } } symbol, Body: { Operations: { Length: 1 } body } } || body[0] is not IReturnOperation { ReturnedValue: { } condition })
            {
                Unsupported(call.Arguments[1].Syntax, "a condition for entries that is no lambda with one expression");
                return null;
            }

            if (Operand(operand) is not { } place)
            {
                return null;
            }

            if (place.Fields.Count > 0 || place.Root == IrPlace.ResultRoot || !(ContractBinder.IsComparedArray(operand.Type!, _method) || ContractBinder.HasTuples(operand.Type, _method)))
            {
                Unsupported(call.Syntax, call.TargetMethod.Name + " on " + Describe(operand) + "; it needs a parameter that is an array or a list of int, long, an enum over them or a sealed class of the same assembly, or a list of tuples");
                return null;
            }

            var (observations, indices, result, state) = (_observations, _indices, _result, _state);
            (_observations, _indices, _result, _state, _entry) = (new List<IrObservation>(), new Dictionary<IrObservation, int>(), null, null, symbol.Parameters[0]);
            var met = Translate(condition);
            met = met is null ? null : AllOf(Values(symbol.Parameters[0].Type, new IrPlace(0, new IrField[0], _old)).Select(Exists).Append(met));
            var read = _observations;
            (_observations, _indices, _result, _state, _entry) = (observations, indices, result, state, null);
            if (met is null)
            {
                return null;
            }

            if (read.Exists(o => o.Kind is not (IrObservationKind.Value or IrObservationKind.IsNull or IrObservationKind.Same) || o.Places.Any(p => p.Fields.Any(IrArray.IsStep))))
            {
                Unsupported(condition.Syntax, "a condition that reads an array, a list, a set, a dictionary or a joined text of an entry");
                return null;
            }

            // The comparison has no place for an exception. C# would throw for such an entry.
            if (!IsTotal(met, read, new HashSet<IrPlace>()))
            {
                Unsupported(condition.Syntax, "a condition that ends in an exception for some entry; ask for null first, as in x != null && x.Units > 0, and do not use checked arithmetic there");
                return null;
            }

            var comparison = IrObservation.Items(place, place, read, isAny ? Not(met) : met);
            if (!_observations.TrueForAll(o => o.Kind != IrObservationKind.Items || o.Equals(comparison)))
            {
                Unsupported(call.Syntax, "a second comparison of arrays or lists; a rule has at most one");
                return null;
            }

            // Two null references are the same. C# throws for null, and so the length is read, which null does not have.
            var length = Observe(IrObservation.Value(place.Then(IrArray.Length), IrType.Int32));
            var all = Observe(comparison);
            return IrExpr.Binary(IrOp.And, IrType.Bool, false, IrExpr.Binary(IrOp.Eq, IrType.Bool, false, length, length), isAny ? Not(all) : all);
        }

        /// <summary>Whether the expression has a value for every entry, if none of <paramref name="there"/> is null.</summary>
        private static bool IsTotal(IrExpr e, IReadOnlyList<IrObservation> read, HashSet<IrPlace> there)
        {
            HashSet<IrPlace> With(bool holds) => [.. there, .. Known(e.Children[0], read, holds)];
            return e.Kind == IrKind.Param ? read[e.Index].Places.All(p => Enumerable.Range(0, p.Fields.Count).All(n => there.Contains(new IrPlace(p.Root, p.Fields.Take(n).ToList(), p.Old))))
                : e.Kind == IrKind.Cond ? IsTotal(e.Children[0], read, there) && IsTotal(e.Children[1], read, With(true)) && IsTotal(e.Children[2], read, With(false))
                : e.Op is IrOp.And or IrOp.Or ? IsTotal(e.Children[0], read, there) && IsTotal(e.Children[1], read, With(e.Op == IrOp.And))
                : !Throws(e) && e.Children.All(c => IsTotal(c, read, there));
        }

        /// <summary>The places that are not null if the expression has this value.</summary>
        private static IEnumerable<IrPlace> Known(IrExpr e, IReadOnlyList<IrObservation> read, bool holds)
            => e.Kind == IrKind.Param ? !holds && read[e.Index] is { Kind: IrObservationKind.IsNull } asked ? [asked.Place] : []
                : e.Op == IrOp.Not ? Known(e.Children[0], read, !holds)
                : e.Op == (holds ? IrOp.And : IrOp.Or) ? e.Children.SelectMany(c => Known(c, read, holds)) : [];
    }
}
