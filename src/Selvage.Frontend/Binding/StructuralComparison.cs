namespace Selvage.Frontend.Binding
{
    internal partial class ObjectTranslator
    {
        // Bound the expanded tree, not just its depth. Repeated fields of the same type can
        // otherwise double the contract at every level, even without a cycle.
        private const int MaxComparisonFields = 128;

        private readonly SortedDictionary<string, IrStorage> _storage = new SortedDictionary<string, IrStorage>(System.StringComparer.Ordinal);
        public IReadOnlyList<IrStorage> Storage => _storage.Values.ToList();

        private static string StorageType(INamedTypeSymbol type)
            => type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Boolean
                ? ContractBinder.MetadataName(type)
                : "[" + type.ContainingAssembly.Name + "]" + ContractBinder.MetadataName(type);

        private IrExpr? SameValues(IInvocationOperation call, bool anyOrder)
        {
            var remaining = MaxComparisonFields;
            var path = new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default);
            if (Operand(call.Arguments[0].Value) is not { } left || Operand(call.Arguments[1].Value) is not { } right)
            {
                return null;
            }

            if (ContractBinder.EntryType(call.TargetMethod.TypeArguments[0]) is { } entry)
            {
                if (_entry != null)
                {
                    Unsupported(call.Syntax, "a comparison of arrays or lists inside of a condition for entries");
                    return null;
                }

                return Entries(entry);
            }

            if (anyOrder)
            {
                Unsupported(call.Syntax, "Spec.SameValuesInAnyOrder on " + call.TargetMethod.TypeArguments[0].ToDisplayString() + "; it compares two arrays or two lists");
                return null;
            }

            return Expand(call.TargetMethod.TypeArguments[0], left, right);

            // Two entries are compared like two arguments of a rule of their own.
            IrExpr? Entries(ITypeSymbol type)
            {
                if (!ContractBinder.IsComparedArray(call.TargetMethod.TypeArguments[0], _method) && ContractBinder.HasEntries(call.TargetMethod.TypeArguments[0], _method))
                {
                    Unsupported(call.Syntax, "Spec." + call.TargetMethod.Name + " on arrays or lists of " + type.ToDisplayString() + "; it compares entries of int, long, an enum over them or a sealed class of the same assembly");
                    return null;
                }

                if (IsArray(left) && IsArray(right))
                {
                    var (observations, indices) = (_observations, _indices);
                    (_observations, _indices) = (new List<IrObservation>(), new Dictionary<IrObservation, int>());
                    var equal = Expand(type, new IrPlace(0, new IrField[0], left.Old), new IrPlace(1, new IrField[0], right.Old));
                    var entries = _observations;
                    (_observations, _indices) = (observations, indices);
                    if (equal is null)
                    {
                        return null;
                    }

                    var comparison = IrObservation.Items(left, right, entries, equal, anyOrder);
                    if (!anyOrder || _observations.TrueForAll(o => !o.AnyOrder || o.Equals(comparison)))
                    {
                        return Observe(comparison);
                    }

                    Unsupported(call.Syntax, "a second comparison of arrays or lists in any order; a rule has at most one");
                    return null;
                }

                Unsupported(call.Syntax, "Spec." + call.TargetMethod.Name + " on arrays or lists that are not parameters of the method");
                return null;
            }

            bool IsArray(IrPlace place) => place.Fields.Count == 0 && place.Root != IrPlace.ResultRoot && _target.Arguments[place.Root].Element != null;

            IrExpr? Expand(ITypeSymbol type, IrPlace a, IrPlace b)
            {
                if (ContractBinder.MapType(type) is { } scalar && ContractBinder.Outside("", type, _method) is null)
                {
                    return IrExpr.Binary(IrOp.Eq, IrType.Bool, false,
                        Observe(IrObservation.Value(a, scalar)), Observe(IrObservation.Value(b, scalar)));
                }

                if (!ContractBinder.IsObjectClass(type, _method.ContainingAssembly) || !type.IsSealed ||
                    type.BaseType?.SpecialType != SpecialType.System_Object || !path.Add(type))
                {
                    Unsupported(call.Syntax, "Spec.SameValues needs a finite tree of sealed classes without a custom base, found " + type.ToDisplayString());
                    return null;
                }

                // Field-like events and captured primary parameters can have hidden storage.
                var members = type.GetMembers();
                if (members.Any(m => m is IEventSymbol && !m.IsStatic) ||
                    type.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is ClassDeclarationSyntax { ParameterList: { } }))
                {
                    Unsupported(call.Syntax, "Spec.SameValues on a class with events or a primary constructor: " + type.Name);
                    return null;
                }

                var owner = ContractBinder.MetadataName((INamedTypeSymbol)type);
                var fields = new SortedDictionary<string, string>(System.StringComparer.Ordinal);
                var firstNull = Observe(IrObservation.IsNull(a));
                var secondNull = Observe(IrObservation.IsNull(b));
                var both = IrExpr.Unary(IrOp.Not, IrType.Bool, false, secondNull);
                foreach (var field in members.OfType<IFieldSymbol>().Where(f => !f.IsStatic).OrderBy(f => f.MetadataName, System.StringComparer.Ordinal))
                {
                    if (--remaining < 0)
                    {
                        Unsupported(call.Syntax, "Spec.SameValues expands to more than 128 instance fields");
                        return null;
                    }

                    var name = new IrField(ContractBinder.MetadataName(field.ContainingType), field.MetadataName);
                    if (Expand(field.Type, a.Then(name), b.Then(name)) is not { } equal)
                    {
                        return null;
                    }

                    fields.Add(field.MetadataName, StorageType((INamedTypeSymbol)field.Type));
                    both = IrExpr.Binary(IrOp.And, IrType.Bool, false, both, equal);
                }

                _storage[owner] = new IrStorage(owner, fields);
                path.Remove(type);
                return IrExpr.Cond(IrType.Bool, firstNull, secondNull, both);
            }
        }

        // A bare parameter always has its entry identity. Its fields, however, must use
        // the heap selected by this operand, independently of the other side.
        private IrPlace? Operand(IOperation op)
        {
            if (ContractBinder.Unwrap(op) is IInvocationOperation call && IsOld(call))
            {
                return Old(call, () => Operand(call.Arguments[0].Value));
            }

            return PlaceOf(op) is { } place ? new IrPlace(place.Root, place.Fields, _old) : null;
        }
    }
}
