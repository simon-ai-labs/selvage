namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// Whether the declaration of a method lets it carry a rule (<c>SEL1009</c>). The binder and a forecast about a method without a rule ask here, so
    /// that they cannot drift apart. The binder reads the clauses between <see cref="Declaration"/> and <see cref="Types"/> and asks for each on its own.
    /// </summary>
    public static class SignatureProfile
    {
        /// <summary>
        /// Why the method cannot carry a rule, in the words of <c>SEL1009</c>; <c>null</c> if it can. It says nothing about the body, about the clauses or about
        /// <c>[Transition]</c>, and nothing about whether a rule can be proven.
        /// </summary>
        public static string? Reason(IMethodSymbol method) => Declaration(method) ?? Types(method, objects: true, floatingPoint: true);

        /// <summary>
        /// The reason that stays when the outer form is changed: a type of the signature, or how the method is called. <c>null</c> if there is none. For a method with too many
        /// parameters, one of them outside the profile, <see cref="Reason"/> names the number first, as the binder does, and to change that alone would lead to the next refusal.
        /// </summary>
        public static string? Obstacle(IMethodSymbol method) => Called(method, objects: true, floatingPoint: true);

        /// <summary>
        /// What would have to change so that the method can carry a rule, if only its outer form prevents it: the number of its parameters, or the
        /// kind of member it is. <c>null</c> if it can carry one already, or if a type or the way it is called prevents it.
        /// </summary>
        public static string? Change(IMethodSymbol method)
        {
            var type = method.ContainingType;
            if (Declaration(method) is null || method.IsGenericMethod || type.IsGenericType || type.IsRefLikeType || Obstacle(method) != null)
            {
                return null;
            }

            if (!AttributeContracts.CanCarryARule(method))
            {
                return "move the body into an ordinary method and call that one here";
            }

            if (ContractBinder.NoHome(method) != null)
            {
                return "move the decision into an ordinary static method that takes the values it needs";
            }

            return method.Parameters.Length > AttributeContracts.MaxParameters ? "take at most " + AttributeContracts.MaxParameters.ToString(CultureInfo.InvariantCulture) + " parameters, for example by handing over an object of a class of the same assembly" : null;
        }

        /// <summary>Why the kind, the place, the number of parameters of the method lets it carry no rule; <c>null</c> if they do.</summary>
        internal static string? Declaration(IMethodSymbol method)
        {
            if (!AttributeContracts.CanCarryARule(method))
            {
                return "only an ordinary method, an accessor of a property or a constructor can carry a rule";
            }

            if (method.IsGenericMethod || method.ContainingType.IsGenericType)
            {
                return "only non-generic methods of non-generic types";
            }

            if (ContractBinder.NoHome(method) is { } noHome)
            {
                return noHome;
            }

            if (method.Parameters.Length > AttributeContracts.MaxParameters)
            {
                return "it has " + method.Parameters.Length.ToString(CultureInfo.InvariantCulture) + " parameters; a rule supports at most " + AttributeContracts.MaxParameters.ToString(CultureInfo.InvariantCulture);
            }

            // A static getter has none either, but it stands for one value, and a rule can say which.
            return method.Parameters.Length == 0 && method.IsStatic && method.MethodKind != MethodKind.PropertyGet ? "it is static and has no parameters; there is no input a rule could speak about" : null;
        }

        /// <summary>Why the method is outside the profile as the target of a rule: how it is called, and the types it takes and returns; <c>null</c> if it is inside.</summary>
        internal static string? Types(IMethodSymbol method, bool objects, bool floatingPoint)
        {
            if (!objects && !method.IsStatic)
            {
                return "'" + method.Name + "' is not a static method";
            }

            if (method.IsGenericMethod || method.ContainingType.IsGenericType)
            {
                return "generic methods and types are not allowed in the first profile";
            }

            if (!AttributeContracts.CanCarryARule(method))
            {
                return "'" + method.Name + "' is not an ordinary method";
            }

            return Called(method, objects, floatingPoint, home: true);
        }

        /// <summary>The part of <see cref="Types"/> that no change of the outer form helps against.</summary>
        /// <param name="home">Whether the type around the method counts as well.</param>
        private static string? Called(IMethodSymbol method, bool objects, bool floatingPoint, bool home = false)
        {
            if (method.IsExtern || method.IsAsync)
            {
                return "extern and async are not allowed";
            }

            if (method.Parameters.Any(p => p.RefKind != RefKind.None) || method.ReturnsByRef || method.ReturnsByRefReadonly)
            {
                return "ref, out and in parameters are not allowed";
            }

            return (home ? ContractBinder.NoHome(method) : null)
                ?? method.Parameters.Select(p => Parameter(p.Type, method, objects, floatingPoint)).FirstOrDefault(problem => problem != null)
                ?? Result(method, objects, floatingPoint);
        }

        private static string? Parameter(ITypeSymbol type, IMethodSymbol method, bool objects, bool floatingPoint)
            => floatingPoint && ContractBinder.FloatingType(type) != null || objects && (ContractBinder.IsComparedArray(type, method) || ContractBinder.HasEntries(type, method) || ContractBinder.HasStructs(type, method) || (ContractBinder.IsEnumerable(type) && ContractBinder.IsText(ContractBinder.EntryType(type))) || ContractBinder.HasKeys(type, method))
                ? null : ContractBinder.Outside("parameter type ", type, method, objects);

        private static string? Result(IMethodSymbol method, bool objects, bool floatingPoint)
            => floatingPoint && ContractBinder.FloatingType(method.ReturnType) != null || objects && (method.ReturnsVoid || IsReturned(method.ReturnType, method))
                ? null : ContractBinder.Outside("return type ", method.ReturnType, method, objects);

        /// <summary>
        /// An array or a list that can be a result (ADR-76): its entries are numbers, strings or of a sealed class. Of structs nothing says in a result that they are not null, and an <c>ImmutableArray</c> is
        /// not made anywhere in the model (ADR-77).
        /// </summary>
        private static bool IsReturned(ITypeSymbol type, IMethodSymbol method)
            => ContractBinder.HasEntries(type, method) && !ContractBinder.IsImmutable(type) && !ContractBinder.HasStructs(type, method) && ContractBinder.EntryType(type)!.IsSealed;
    }
}
