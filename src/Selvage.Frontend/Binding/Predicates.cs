namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// <c>xs.All(x => …)</c>, <c>xs.Any(x => …)</c> and <c>xs.Count(x => …)</c> in a clause (ADR-63, ADR-74). The comparison of ADR-10 has the meaning already: <c>xs</c> compared with itself, where two entries count as the same if the first one
    /// meets the condition, is true exactly if all entries meet it. The condition can also name the call (ADR-73): its arguments follow the two entries.
    /// <c>Count</c> is the number of positions at which the two entries count as the same.
    /// </summary>
    internal partial class ObjectTranslator
    {
        private IParameterSymbol? _entry;

        /// <summary>The places that are not null in any call the rule is about, because a precondition asks for it (ADR-73).</summary>
        private readonly HashSet<IrPlace> _given = new HashSet<IrPlace>();

        /// <summary>Whether what is being read lies in a condition for entries.</summary>
        protected bool IsCondition => _entry != null;

        /// <summary><c>All</c>, <c>Any</c> and <c>Count</c> with a condition.</summary>
        private static bool IsPredicate(IMethodSymbol method) => method is { Name: "All" or "Any" or "Count", IsStatic: true, Parameters: { Length: 2 } }
            && (IsOfLinq(method) || (ContractBinder.MetadataName(method.ContainingType), method.ContainingAssembly.Name) is ("System.Linq.ImmutableArrayExtensions", "System.Collections.Immutable"));

        /// <summary><c>Any</c> and <c>Count</c> without one, of an array or a list: a question about the length (ADR-74).</summary>
        private static bool AsksForLength(IInvocationOperation call) => call is { TargetMethod: { Name: "Any" or "Count", Parameters: { Length: 1 } } method } && IsOfLinq(method)
            && ContractBinder.EntryType(Narrowed(call.Arguments[0].Value).Type) is not null;

        private IrExpr? OfLength(IInvocationOperation call)
        {
            if (Into(call, Narrowed(call.Arguments[0].Value), IrArray.Length) is not { } place)
            {
                return null;
            }

            var length = Observe(IrObservation.Value(place, IrType.Int32));
            return call.TargetMethod.Name == "Count" ? length : IrExpr.Binary(IrOp.Gt, IrType.Bool, false, length, IrExpr.Int32(0));
        }

        /// <summary>The operand before C# made an interface of it.</summary>
        private static IOperation Narrowed(IOperation operand)
        {
            while (operand is IParenthesizedOperation or IConversionOperation { OperatorMethod: null, Conversion: { IsReference: true, IsImplicit: true } })
            {
                operand = operand is IConversionOperation widening ? widening.Operand : ((IParenthesizedOperation)operand).Operand;
            }

            return operand;
        }

        private static bool IsOfLinq(IMethodSymbol method) => method.IsStatic
            && ContractBinder.MetadataName(method.ContainingType) == "System.Linq.Enumerable" && method.ContainingAssembly.Name == "System.Linq";

        private IrExpr? OfEntries(IInvocationOperation call)
        {
            var isAny = call.TargetMethod.Name == "Any";
            if (_entry != null)
            {
                Unsupported(call.Syntax, "a condition for the entries of an array or a list inside of another one");
                return null;
            }

            var (operand, number) = Cut(Narrowed(call.Arguments[0].Value));
            if (ContractBinder.Unwrap(call.Arguments[1].Value) is not IAnonymousFunctionOperation { Symbol: { Parameters: { Length: 1 } } symbol, Body: { Operations: { Length: 1 } body } } || body[0] is not IReturnOperation { ReturnedValue: { } condition })
            {
                Unsupported(call.Arguments[1].Syntax, "a condition for entries that is no lambda with one expression");
                return null;
            }

            IrPlace? upTo = null;
            if ((number != null && (upTo = Number(number, number, "a number of entries that is no parameter, variable, field or result")) is null) || Operand(operand) is not { } place)
            {
                return null;
            }

            if (place.Fields.Count > 0 || !(ContractBinder.IsComparedArray(operand.Type, _method) || ContractBinder.HasStructs(operand.Type, _method) || (place.Root != IrPlace.ResultRoot && ContractBinder.IsText(ContractBinder.EntryType(operand.Type)))))
            {
                Unsupported(call.Syntax, call.TargetMethod.Name + " on " + Describe(operand) + "; it needs a parameter that is an array, a list, an IEnumerable<T> or an ImmutableArray<T> of int, long, an enum over them, string or a class of the same assembly, which is sealed for an array, or one of these but an array of structs of the same assembly or tuples, or a result that is an array or a list of int, long, an enum over them or a sealed class of the same assembly, or a list of structs of it or tuples");
                return null;
            }

            var (observations, indices) = (_observations, _indices);
            (_observations, _indices, _entry) = (new List<IrObservation>(), new Dictionary<IrObservation, int>(), symbol.Parameters[0]);
            var met = TranslateWhole(condition);
            var values = Values(symbol.Parameters[0].Type, new IrPlace(0, [], _old)).ToList();
            met = met is null ? null : AllOf(values.Select(Exists).Append(met));
            var read = _observations;
            (_observations, _indices, _entry) = (observations, indices, null);
            if (met is null)
            {
                return null;
            }

            if (read.Exists(o => o.Kind is not (IrObservationKind.Value or IrObservationKind.IsNull or IrObservationKind.Same) || o.Places.Any(p => p.Fields.Any(f => IrArray.IsStep(f) && (p.Root < IrObservation.CallRoot || !f.Equals(IrArray.Length))))))
            {
                Unsupported(condition.Syntax, "a condition that reads an array, a list, a set, a dictionary or a joined text of an entry, or an entry of another array");
                return null;
            }

            // An object in the result can be one that the method has made.
            if (place.Root == IrPlace.ResultRoot && read.Exists(o => o.Places.Any(p => p.Root is >= 0 and < IrObservation.CallRoot && p.Old)))
            {
                Unsupported(condition.Syntax, "a condition that reads an entry of the result before the call");
                return null;
            }

            // C# reads this for the first entry already, and throws if an object on the way is missing.
            var there = new HashSet<IrPlace>(_method.Parameters.SelectMany(p => Values(p.Type, new IrPlace(Argument(p), [], true)).Concat(Values(p.Type, new IrPlace(Argument(p), [], false))))
                .Concat(Enumerable.Repeat(new IrPlace(0, [], true), _target.IsInstance ? 1 : 0)).Concat(_given).Select(p => new IrPlace(p.Root + IrObservation.CallRoot, p.Fields, p.Old)));
            var needed = Always(met).Distinct().SelectMany(n => read[n].Places.Where(p => p.Root >= IrObservation.CallRoot && !Above(p).All(there.Contains)).Select(p => (Place: p, read[n].Kind, read[n].Type))).ToList();
            there.UnionWith(needed.SelectMany(n => Above(n.Place)));

            // The comparison has no place for an exception. C# would throw for such an entry.
            if (!IsTotal(met, read, there) || needed.Exists(n => n.Type is IrType.Single or IrType.Double))
            {
                Unsupported(condition.Syntax, "a condition that ends in an exception for some entry; ask for null first, as in x != null && x.Units > 0, and do not use checked arithmetic there");
                return null;
            }

            // Two null references are the same. C# throws for null, and so the length is read, which null does not have.
            var length = Observe(IrObservation.Value(place.Then(IrArray.Length), IrType.Int32));
            var exists = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, length, length);
            if (needed.Count > 0)
            {
                // The same for what is missing in the call, as soon as an entry counts.
                var none = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, length, IrExpr.Int32(0));
                if (upTo != null)
                {
                    none = IrExpr.Binary(IrOp.Or, IrType.Bool, false, none, IrExpr.Binary(IrOp.Le, IrType.Bool, false, Observe(IrObservation.Value(upTo, IrType.Int32)), IrExpr.Int32(0)));
                }

                var all = needed.Select(n => (n.Kind, n.Type, Place: new IrPlace(n.Place.Root - IrObservation.CallRoot, n.Place.Fields, n.Place.Old)))
                    .Select(n => Observe(n.Kind == IrObservationKind.Value ? IrObservation.Value(n.Place, n.Type) : IrObservation.IsNull(n.Place))).Distinct()
                    .Select(o => IrExpr.Binary(IrOp.Eq, IrType.Bool, false, o, o)).Aggregate((a, b) => IrExpr.Binary(IrOp.And, IrType.Bool, false, a, b));
                exists = IrExpr.Binary(IrOp.And, IrType.Bool, false, exists, IrExpr.Binary(IrOp.Or, IrType.Bool, false, none, all));
            }

            // The precondition knows no result.
            if (place.Root != IrPlace.ResultRoot && values.Count > 0)
            {
                _asked[new IrPlace(place.Root, [], true)] = symbol.Parameters[0].Type;
            }

            if (call.TargetMethod.Name == "Count")
            {
                // Null has no number of entries either, so only what is missing in the call is left to ask for.
                var count = Observe(IrObservation.Items(place, place, read, met, upTo: upTo, counts: true));
                return needed.Count > 0 ? IrExpr.Cond(IrType.Int32, exists, count, IrExpr.Int32(0)) : count;
            }

            var every = Observe(IrObservation.Items(place, place, read, isAny ? Not(met) : met, upTo: upTo));
            return IrExpr.Binary(IrOp.And, IrType.Bool, false, exists, isAny ? Not(every) : every);
        }

        /// <summary>The array or the list, and with <c>Take</c> the number of entries that count (ADR-12).</summary>
        private static (IOperation Entries, IOperation? Number) Cut(IOperation op)
            => op is IInvocationOperation { TargetMethod: { Name: "Take", IsStatic: true, Parameters: { Length: 2 } } method } taken && IsOfLinq(method) ? (Narrowed(taken.Arguments[0].Value), taken.Arguments[1].Value) : (op, null);

        /// <summary>The place of an <c>int</c>, or <c>null</c> after a diagnostic, which says at <paramref name="at"/> that <paramref name="what"/> has no meaning.</summary>
        private IrPlace? Number(IOperation op, IOperation at, string what)
        {
            var (observations, indices) = (_observations, _indices);
            (_observations, _indices) = (new List<IrObservation>(), new Dictionary<IrObservation, int>());
            var isNumber = op.Type?.SpecialType == SpecialType.System_Int32;
            var value = isNumber ? Translate(op) : null;
            var place = value?.Kind == IrKind.Result ? new IrPlace(IrPlace.ResultRoot, [], false) : value?.Kind == IrKind.Param && _observations[value.Index] is { Kind: IrObservationKind.Value, Type: IrType.Int32 } ? _observations[value.Index].Place : null;
            (_observations, _indices) = (observations, indices);
            if (place is null && (!isNumber || value != null))
            {
                Unsupported(at.Syntax, what);
            }

            return place;
        }

        /// <summary>The operands of <c>&amp;&amp;</c>.</summary>
        private static IEnumerable<IOperation> Parts(IOperation op)
        {
            op = ContractBinder.Unwrap(op);
            return op is IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd, OperatorMethod: null } both ? Parts(both.LeftOperand).Concat(Parts(both.RightOperand)) : new[] { op };
        }

        /// <summary>The parameter that is not null if this holds: <c>p != null</c> or <c>p is not null</c>.</summary>
        private static IParameterSymbol? Present(IOperation op)
        {
            var asked = op is IBinaryOperation { OperatorKind: BinaryOperatorKind.NotEquals, OperatorMethod: null } unequal ? IsNull(unequal.RightOperand) ? unequal.LeftOperand : IsNull(unequal.LeftOperand) ? unequal.RightOperand : null
                : op is IIsPatternOperation { Pattern: INegatedPatternOperation { Pattern: IConstantPatternOperation nothing } } test && IsNull(nothing.Value) ? test.Value : null;
            while (asked != null && ContractBinder.Unwrap(asked) is IConversionOperation { OperatorMethod: null, Conversion: { IsReference: true, IsImplicit: true } } widening)
            {
                asked = widening.Operand;
            }

            return asked != null && ContractBinder.Unwrap(asked) is IParameterReferenceOperation { Parameter: var parameter } ? parameter : null;
        }

        /// <summary>The references on the way to a place. What is passed does not change, so there is one of it.</summary>
        private static IEnumerable<IrPlace> Above(IrPlace p) => Enumerable.Range(0, p.Fields.Count).Select(n => new IrPlace(p.Root, p.Fields.Take(n).ToList(), p.Old || n == 0));

        /// <summary>The observations that C# reads for every entry it looks at.</summary>
        private static IEnumerable<int> Always(IrExpr e) => e.Kind == IrKind.Param ? new[] { e.Index }
            : (e.Kind == IrKind.Cond || e.Op is IrOp.And or IrOp.Or ? e.Children.Take(1) : e.Children).SelectMany(Always);

        /// <summary>Whether the expression has a value for every entry, if none of <paramref name="there"/> is null.</summary>
        private static bool IsTotal(IrExpr e, IReadOnlyList<IrObservation> read, HashSet<IrPlace> there)
        {
            HashSet<IrPlace> With(bool holds) => [.. there, .. Known(e.Children[0], read, holds)];
            return e.Kind == IrKind.Param ? read[e.Index].Places.All(p => Above(p).All(there.Contains))
                : e.Kind == IrKind.Cond ? IsTotal(e.Children[0], read, there) && IsTotal(e.Children[1], read, With(true)) && IsTotal(e.Children[2], read, With(false))
                : e.Op is IrOp.And or IrOp.Or ? IsTotal(e.Children[0], read, there) && IsTotal(e.Children[1], read, With(e.Op == IrOp.And))
                : !Throws(e) && e.Children.All(c => IsTotal(c, read, there));
        }

        /// <summary>The places that are not null if the expression has this value.</summary>
        private static IEnumerable<IrPlace> Known(IrExpr e, IReadOnlyList<IrObservation> read, bool holds)
            => e.Kind == IrKind.Param ? !holds && read[e.Index] is { Kind: IrObservationKind.IsNull, Place: var asked } ? [new IrPlace(asked.Root, asked.Fields, asked.Old || asked.Fields.Count == 0)] : []
                : e.Op == IrOp.Not ? Known(e.Children[0], read, !holds)
                : e.Op == (holds ? IrOp.And : IrOp.Or) ? e.Children.SelectMany(c => Known(c, read, holds))
                // The comparison of two strings is a choice, also the one with null. A branch that always has the other value was not taken.
                : e.Kind == IrKind.Cond && Is(e.Children[1], !holds) ? Known(e.Children[0], read, false).Concat(Known(e.Children[2], read, holds))
                : e.Kind == IrKind.Cond && Is(e.Children[2], !holds) ? Known(e.Children[0], read, true).Concat(Known(e.Children[1], read, holds)) : [];

        private static bool Is(IrExpr e, bool value) => e is { Kind: IrKind.Const, Type: IrType.Bool } && e.Value == (value ? "true" : "false");
    }
}
