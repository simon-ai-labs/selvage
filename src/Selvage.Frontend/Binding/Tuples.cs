namespace Selvage.Frontend.Binding
{
    /// <summary>Tuples in a clause (ADR-78): their parts, and <c>==</c> and <c>!=</c> between two of them.</summary>
    internal partial class ObjectTranslator
    {
        /// <summary>The structs in an argument of the type: itself and, in a tuple, its parts. None of these places is null, which the model does not know by itself.</summary>
        private IEnumerable<IrPlace> Values(ITypeSymbol type, IrPlace place)
            => !ContractBinder.IsStruct(type, _method.ContainingAssembly) ? Enumerable.Empty<IrPlace>()
                : !ContractBinder.IsTuple(type) ? new[] { place }
                : new[] { place }.Concat(((INamedTypeSymbol)type).TupleElements.SelectMany(p => Values(p.Type, place.Then(ContractBinder.FieldOf(p)))));

        private IrExpr Exists(IrPlace place) => Not(Observe(IrObservation.IsNull(place)));

        private static IrExpr AllOf(IEnumerable<IrExpr> conditions) => conditions.Aggregate((all, one) => IrExpr.Binary(IrOp.And, IrType.Bool, false, all, one));

        /// <summary>The entries of lists of tuples that the clauses name, with the type of each and the list it is in.</summary>
        private readonly List<(IrPlace List, IrField Step, ITypeSymbol Type)> _entries = new List<(IrPlace List, IrField Step, ITypeSymbol Type)>();

        /// <summary>The lists of tuples about whose entries a clause says something with <c>All</c> or <c>Any</c>.</summary>
        private readonly List<(int Root, ITypeSymbol Type)> _lists = new List<(int Root, ITypeSymbol Type)>();

        /// <summary>
        /// Remembers that a clause names an entry of a list of tuples. Without a step it is at a computed position (ADR-79), and the rule speaks of all entries then, which is
        /// possible only for a list that is a parameter itself.
        /// </summary>
        private void Named(IrPlace list, IrField? step, ITypeSymbol type)
        {
            if (step is null && list.Fields.Count == 0)
            {
                _lists.Add((list.Root, type));
            }
            else if (step is { } index && !index.Equals(IrArray.Length))
            {
                _entries.Add((list, index, type));
            }
        }

        /// <summary>
        /// That the entries of lists of tuples which the clauses name are not null, which the model does not know by itself; <c>null</c> without one. It is said only of an entry that
        /// is there, and of every entry where a clause has a condition for them. Of another entry that the code reads nothing is assumed, and the rule stays open.
        /// </summary>
        public IrExpr? Entries()
        {
            var conditions = new List<IrExpr>();
            foreach (var (list, step, type) in _entries.Distinct())
            {
                // As in a || b: what is asked later is read only if the references on the way to it are there.
                var missing = Enumerable.Range(0, list.Fields.Count + 1).Select(n => Observe(IrObservation.IsNull(new IrPlace(list.Root, list.Fields.Take(n).ToList(), true))))
                    .Append(IrExpr.Binary(IrOp.Le, IrType.Bool, false, Observe(IrObservation.Value(list.Then(IrArray.Length), IrType.Int32)), IrExpr.Int32(int.Parse(step.Name, System.Globalization.CultureInfo.InvariantCulture))));
                var there = AllOf(Values(type, list.Then(step)).Select(Exists));
                conditions.Add(missing.Reverse().Aggregate(there, (rest, none) => IrExpr.Binary(IrOp.Or, IrType.Bool, false, none, rest)));
            }

            conditions.AddRange(_lists.GroupBy(l => l.Root).Select(l => WithoutNull(l.Key, l.First().Type)));
            return conditions.Count == 0 ? null : AllOf(conditions);
        }

        /// <summary>That no entry of a list is null, and no struct in one (ADR-73). It is true for a list that is null.</summary>
        private IrExpr WithoutNull(int root, ITypeSymbol type)
        {
            var (observations, indices) = (_observations, _indices);
            (_observations, _indices) = (new List<IrObservation>(), new Dictionary<IrObservation, int>());
            var there = AllOf(Values(type, new IrPlace(0, [], true)).Select(Exists));
            var read = _observations;
            (_observations, _indices) = (observations, indices);
            var list = new IrPlace(root, [], true);
            return Observe(IrObservation.Items(list, list, read, there));
        }

        /// <summary>An operand of a comparison of tuples: the place of a whole one, or the parts of one that is written out.</summary>
        private readonly struct TupleExpr
        {
            public TupleExpr(ITypeSymbol type, IrPlace place)
            {
                Type = type; Place = place; Written = null;
            }

            public TupleExpr(ITypeSymbol? type, IOperation written)
            {
                Type = type; Place = null; Written = written;
            }

            /// <summary>Null for a written null without a type.</summary>
            public ITypeSymbol? Type { get; }
            public IrPlace? Place { get; }
            public IOperation? Written { get; }
        }

        /// <summary>
        /// <c>a == b</c> for two tuples. C# compares the parts with the <c>==</c> of their types, from the first on, after it has evaluated both sides; the names of the parts do not count
        /// (C# 7.3, tuple equality). No method of <c>ValueTuple</c> runs.
        /// </summary>
        private IrExpr? OfTuples(ITupleBinaryOperation comparison)
        {
            var evaluated = new List<IrExpr>();
            if (Side(comparison.LeftOperand) is not { } left || Side(comparison.RightOperand) is not { } right || Equal(comparison, left, right, evaluated) is not { } equal)
            {
                return null;
            }

            // Every part is evaluated before the first two are compared.
            equal = evaluated.AsEnumerable().Reverse().Aggregate(equal, (rest, part) => Evaluated(part, rest));
            return comparison.OperatorKind == BinaryOperatorKind.NotEquals ? Not(equal) : equal;
        }

        /// <summary>One side of a comparison, or null after a diagnostic.</summary>
        private TupleExpr? Side(IOperation op)
        {
            // Around a part that is compared the compiler writes the conversion to the type of the comparison; that one follows from the two types again.
            while (op is IParenthesizedOperation or IConversionOperation { OperatorMethod: null, IsImplicit: true, Type: { IsTupleType: true } })
            {
                op = op is IConversionOperation conversion ? conversion.Operand : ((IParenthesizedOperation)op).Operand;
            }

            if (op is ITupleOperation || op.Type is not { IsTupleType: true })
            {
                return new TupleExpr(op.Type, op);
            }

            // An argument itself is the one that was passed; its parts are read at the same time as when the clause names them one by one.
            var isOld = _old || (op is IInvocationOperation call && IsOld(call));
            return PlaceOf(op) is { } place ? new TupleExpr(op.Type, new IrPlace(place.Root, place.Fields, isOld)) : null;
        }

        private IrExpr? Equal(ITupleBinaryOperation whole, TupleExpr left, TupleExpr right, List<IrExpr> evaluated)
        {
            if (Parts(left) is { } first && Parts(right) is { } second)
            {
                var conditions = new List<IrExpr>();
                foreach (var (one, other) in first.Zip(second, (a, b) => (a, b)))
                {
                    if (one is not { } a || other is not { } b || Equal(whole, a, b, evaluated) is not { } equal)
                    {
                        return null;
                    }

                    conditions.Add(equal);
                }

                return AllOf(conditions);
            }

            var (type, otherType) = (left.Type, right.Type);
            if (ContractBinder.MapType(type) is not null && ContractBinder.MapType(otherType) is not null)
            {
                return Scalar(left, evaluated) is not { } a || Scalar(right, evaluated) is not { } b ? null : Same(whole, a, type!, b, otherType!);
            }

            var (isNull, otherIsNull) = (left.Written is { } l && IsNull(l), right.Written is { } r && IsNull(r));
            if ((ContractBinder.IsText(type) || isNull) && (ContractBinder.IsText(otherType) || otherIsNull) && !(isNull && otherIsNull))
            {
                return TextOf(left, evaluated) is not { } a || TextOf(right, evaluated) is not { } b ? null
                    : IrExpr.Cond(IrType.Bool, a.IsNull, b.IsNull, IrExpr.Cond(IrType.Bool, b.IsNull, IrExpr.Bool(false), SameText(a, b)));
            }

            if ((ContractBinder.OptionalValue(type) ?? ContractBinder.OptionalValue(otherType)) is { } content && (isNull || Content(type) is not null) && (otherIsNull || Content(otherType) is not null))
            {
                return OptionalOf(left, content, evaluated) is not { } a || OptionalOf(right, content, evaluated) is not { } b
                    || Same(whole, a.Value, isNull ? content : Content(type)!, b.Value, otherIsNull ? content : Content(otherType)!) is not { } values ? null
                    : IrExpr.Cond(IrType.Bool, a.IsNull, b.IsNull, IrExpr.Cond(IrType.Bool, b.IsNull, IrExpr.Bool(false), values));
            }

            if (isNull != otherIsNull && (isNull ? right : left) is { Type: { IsReferenceType: true } asked } reference && AsksReference(asked))
            {
                return (reference.Place ?? PlaceOf(reference.Written!)) is { } at ? Observe(IrObservation.IsNull(at)) : null;
            }

            Unsupported(whole.Syntax, $"== of two tuples with parts of the types {type?.ToDisplayString() ?? "null"} and {otherType?.ToDisplayString() ?? "null"}");
            return null;
        }

        /// <summary>The type of a value, or of that in a <c>Nullable</c>.</summary>
        private static ITypeSymbol? Content(ITypeSymbol? type) => ContractBinder.OptionalValue(type) ?? (ContractBinder.MapType(type) is not null ? type : null);

        /// <summary>Whether <c>==</c> with null asks whether the object is there: no class above it has an operator of its own.</summary>
        private static bool AsksReference(ITypeSymbol type)
        {
            for (ITypeSymbol? at = type; at != null; at = at.BaseType)
            {
                if (at.GetMembers("op_Equality").Length > 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>The parts of a side that is a tuple; null for another one. A part that no clause can name is null, after a diagnostic.</summary>
        private List<TupleExpr?>? Parts(TupleExpr side)
            => side.Written is ITupleOperation written ? written.Elements.Select(Side).ToList()
                : side.Place is { } place && side.Type is INamedTypeSymbol { IsTupleType: true } tuple ? tuple.TupleElements.Select(p => (TupleExpr?)new TupleExpr(p.Type, place.Then(ContractBinder.FieldOf(p)))).ToList()
                : null;

        private IrExpr? Scalar(TupleExpr side, List<IrExpr> evaluated)
            => side.Place is { } place ? Observe(IrObservation.Value(place, ContractBinder.MapType(side.Type)!.Value)) : Kept(Translate(side.Written!), evaluated);

        private TextExpr? TextOf(TupleExpr side, List<IrExpr> evaluated)
        {
            var text = side.Place is { } place ? At(place) : Text(side.Written!);
            _ = Kept(text?.IsNull, evaluated);
            return text;
        }

        private OptionalExpr? OptionalOf(TupleExpr side, ITypeSymbol content, List<IrExpr> evaluated)
        {
            if (side.Written is { } nothing && IsNull(nothing))
            {
                return new OptionalExpr(IrExpr.Bool(true), Zero(content));
            }

            if (ContractBinder.OptionalValue(side.Type) is not { } held)
            {
                return Scalar(side, evaluated) is { } value ? new OptionalExpr(IrExpr.Bool(false), value) : null;
            }

            var optional = side.Place is { } place
                ? new OptionalExpr(Observe(IrObservation.IsNull(place)), Observe(IrObservation.Value(place.Then(ContractBinder.OptionalField(held)), ContractBinder.MapType(held)!.Value)))
                : Optional(side.Written!);
            _ = Kept(optional?.IsNull, evaluated);
            return optional;
        }

        /// <summary>Remembers a part that is written out and can be an error: that is one for the whole comparison, whatever the parts before it are.</summary>
        private IrExpr? Kept(IrExpr? part, List<IrExpr> evaluated)
        {
            if (part != null && CanFail(part))
            {
                evaluated.Add(part);
            }

            return part;
        }

        /// <summary>Whether two values are the same, in the wider one of their types. C# compares there, and it keeps every value.</summary>
        private IrExpr? Same(ITupleBinaryOperation whole, IrExpr one, ITypeSymbol type, IrExpr other, ITypeSymbol otherType)
        {
            if (Converted(one, type, otherType) is { } widened && widened.Type == other.Type)
            {
                one = widened;
            }
            else if (Converted(other, otherType, type) is { } back && back.Type == one.Type)
            {
                other = back;
            }
            else
            {
                Unsupported(whole.Syntax, $"== of two tuples with parts of the types {type.ToDisplayString()} and {otherType.ToDisplayString()}");
                return null;
            }

            return IrExpr.Binary(IrOp.Eq, IrType.Bool, false, one, other);
        }
    }
}
