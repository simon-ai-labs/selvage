namespace Selvage.Frontend.Binding
{
    /// <summary>Something that a clause of a rule may name.</summary>
    public sealed class ClauseName
    {
        internal ClauseName(string text, ITypeSymbol type, bool changesInTheCall)
        {
            Text = text;
            Type = type.ToDisplayString();
            ChangesInTheCall = changesInTheCall;
        }

        /// <summary>The expression as it is written in the clause.</summary>
        public string Text { get; }

        public string Type { get; }

        /// <summary>Whether it can have another value before the call, which <c>Spec.Old</c> then names.</summary>
        public bool ChangesInTheCall { get; }
    }

    /// <summary>Says what the clauses of a rule at a method may name: its parameters, its result and the stored fields of objects, one step far.</summary>
    public static class ClauseNames
    {
        public static IReadOnlyList<ClauseName> Of(Compilation compilation, IMethodSymbol method)
        {
            var names = new List<ClauseName>();
            var taken = new HashSet<string>(method.Parameters.Select(p => p.Name));
            foreach (var parameter in method.Parameters)
            {
                names.Add(new ClauseName(parameter.Name, parameter.Type, false));
                names.AddRange(Fields(compilation, method, parameter.Type, name => parameter.Name + "." + name));
            }

            if (!method.IsStatic)
            {
                names.AddRange(Fields(compilation, method, method.ContainingType, name => taken.Contains(name) ? "this." + name : name));
            }

            if (!method.ReturnsVoid)
            {
                names.Add(new ClauseName("result", method.ReturnType, false));
                names.AddRange(Fields(compilation, method, method.ReturnType, name => "result." + name));
            }

            return names;
        }

        /// <summary>The fields that C# lets the method read and the profile has a type for, and the properties that only read such a field.</summary>
        private static IEnumerable<ClauseName> Fields(Compilation compilation, IMethodSymbol method, ITypeSymbol owner, System.Func<string, string> written)
        {
            var seen = new HashSet<string>();
            for (var type = owner; ContractBinder.IsObject(type, method.ContainingAssembly); type = type.BaseType)
            {
                foreach (var member in (ContractBinder.IsTuple(type) ? ((INamedTypeSymbol)type!).TupleElements.CastArray<ISymbol>() : type!.GetMembers()).Where(m => !m.IsStatic && m.CanBeReferencedByName && compilation.IsSymbolAccessibleWithin(m, method.ContainingType)))
                {
                    var field = member as IFieldSymbol ?? (member is IPropertySymbol { GetMethod: { } getter } property && compilation.IsSymbolAccessibleWithin(getter, method.ContainingType) ? ObjectTranslator.Stored(property) : null);
                    if (field is not null && IsKnown(field, method) && seen.Add(member.Name))
                    {
                        yield return new ClauseName(written(member.Name), field.Type, !field.IsReadOnly);
                    }
                }
            }
        }

        /// <summary>A field of the type <c>object</c>, such as the one of a <c>lock</c>, can be compared with <c>null</c>.</summary>
        private static bool IsKnown(IFieldSymbol field, IMethodSymbol method)
            => field.RefKind == RefKind.None && (ContractBinder.IsTuple(field.ContainingType) || !ContractBinder.IsStruct(field.Type, method.ContainingAssembly))
                && (field.Type.SpecialType == SpecialType.System_Object || ContractBinder.IsArray(field.Type, method) || ContractBinder.FloatingType(field.Type) != null
                    || ContractBinder.Outside("", field.Type, method, objects: true) is null);
    }
}
