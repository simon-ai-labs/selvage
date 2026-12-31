namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// What holds for every object of a class: the <c>Spec.Always</c> of the class (ADR-63). Every method that writes one of the fields it names, and
    /// every constructor, has to keep it; the others can then rely on it.
    /// </summary>
    public sealed class ClassRule
    {
        private ClassRule(INamedTypeSymbol type, IReadOnlyList<IInvocationOperation> clauses, IReadOnlyList<IFieldSymbol> fields, IReadOnlyList<IMethodSymbol> keepers)
        {
            Type = type; Clauses = clauses; Fields = fields; Keepers = keepers;
        }

        public INamedTypeSymbol Type { get; }

        /// <summary>The calls of <c>Spec.Always</c>.</summary>
        public IReadOnlyList<IInvocationOperation> Clauses { get; }

        /// <summary>The fields they name.</summary>
        public IReadOnlyList<IFieldSymbol> Fields { get; }

        /// <summary>The constructors and every method that writes one of these fields.</summary>
        public IReadOnlyList<IMethodSymbol> Keepers { get; }

        public bool IsKeptBy(IMethodSymbol method) => Keepers.Contains(method, SymbolEqualityComparer.Default);

        /// <summary>
        /// Whether the rule of the method starts from the rule of the class. A private method that writes none of the fields can be called while the
        /// rule does not hold, and its rule says nothing about the class.
        /// </summary>
        public bool HoldsAtStartOf(IMethodSymbol method)
            => !method.IsStatic && method.MethodKind != MethodKind.Constructor && (IsKeptBy(method) || method.DeclaredAccessibility != Accessibility.Private);

        /// <summary>The rules of all classes. A class whose rule cannot be used has none here, and an error says why.</summary>
        internal static IReadOnlyList<ClassRule> Read(Compilation compilation, System.Action<Diagnostic> report, CancellationToken cancellationToken)
        {
            var calls = new List<(INamedTypeSymbol Type, InvocationExpressionSyntax Call, SemanticModel Model)>();
            var refused = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var model = compilation.GetSemanticModel(tree);
                foreach (var call in AttributeContracts.AlwaysCalls(model, tree.GetRoot(cancellationToken)))
                {
                    var type = model.GetEnclosingSymbol(call.SpanStart, cancellationToken)!.ContainingType;
                    if (Misplaced(model, call, cancellationToken))
                    {
                        refused.Add(type);
                        report(Diagnostic.Create(SelDiagnostics.ClassRule, call.GetLocation(), type.Name,
                            "Spec.Always stands in a private method of the class that has no parameters, returns nothing and contains nothing else"));
                    }
                    else
                    {
                        calls.Add((type, call, model));
                    }
                }
            }

            var rules = new List<ClassRule>();
            foreach (var group in calls.GroupBy(c => c.Type, (IEqualityComparer<INamedTypeSymbol>)SymbolEqualityComparer.Default).Where(g => !refused.Contains(g.Key)))
            {
                var sound = true;
                void Problem(Location at, string why)
                {
                    sound = false;
                    report(Diagnostic.Create(SelDiagnostics.ClassRule, at, group.Key.Name, why));
                }

                if (Outside(group.Key) is { } outside)
                {
                    Problem(group.First().Call.GetLocation(), outside);
                    continue;
                }

                var clauses = new List<IInvocationOperation>();
                var fields = new List<IFieldSymbol>();
                foreach (var (_, call, model) in group)
                {
                    var invalid = model.GetDiagnostics(call.Span, cancellationToken).Where(d => d.DefaultSeverity == DiagnosticSeverity.Error).ToList();
                    if (invalid.Count > 0 || !(model.GetOperation(call, cancellationToken) is IInvocationOperation clause))
                    {
                        sound = false;
                        invalid.ForEach(report);
                        if (invalid.Count == 0)
                        {
                            report(Diagnostic.Create(SelDiagnostics.Dynamic, call.GetLocation(), group.Key.Name));
                        }

                        continue;
                    }

                    clauses.Add(clause);
                    fields.AddRange(Named(clause, group.Key, Problem));
                }

                if (sound && fields.Count == 0)
                {
                    Problem(group.First().Call.GetLocation(), "Spec.Always names no field of the class");
                }

                fields = fields.Distinct<IFieldSymbol>(SymbolEqualityComparer.Default).ToList();
                var keepers = Writers(compilation, group.Key, fields, Problem, cancellationToken);
                if (sound)
                {
                    rules.Add(new ClassRule(group.Key, clauses, fields, keepers));
                }
            }

            return rules;
        }

        /// <summary>Whether the call stands anywhere but in a method that holds only such calls.</summary>
        private static bool Misplaced(SemanticModel model, InvocationExpressionSyntax call, CancellationToken cancellationToken)
        {
            if (call.Ancestors().OfType<MemberDeclarationSyntax>().First() is not MethodDeclarationSyntax holder
                || model.GetDeclaredSymbol(holder, cancellationToken) is not { DeclaredAccessibility: Accessibility.Private, IsStatic: false, IsAsync: false, IsGenericMethod: false, ReturnsVoid: true, Parameters.Length: 0 } method
                || method.ExplicitInterfaceImplementations.Length > 0)
            {
                return true;
            }

            var own = holder.ExpressionBody is { } arrow ? arrow.Expression == call : holder.Body!.Statements.Any(s => s is ExpressionStatementSyntax { Expression: { } e } && e == call);
            return !own || holder.Body is { } body && body.Statements.Any(s => !(s is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax other } && AttributeContracts.AlwaysCalls(model, other).Contains(other)));
        }

        /// <summary>Why objects of this type can have no such rule.</summary>
        private static string? Outside(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class || type.IsStatic)
            {
                return "only a class has one";
            }

            if (type.IsRecord)
            {
                return "it is a record, and 'with' makes an object without one of its constructors";
            }

            if (!type.IsSealed)
            {
                return "the class is not sealed; a subclass could be constructed or changed in another assembly";
            }

            if (type.BaseType!.SpecialType != SpecialType.System_Object)
            {
                return "it has a base class; the rules of a class cover only one that derives directly from object";
            }

            for (var at = type; at != null; at = at.ContainingType)
            {
                if (at.IsGenericType)
                {
                    return "the class is generic";
                }
            }

            return type.GetMembers().OfType<IMethodSymbol>().Any(m => m.MethodKind == MethodKind.Destructor) ? "it has a finalizer, which also runs for an object whose constructor has thrown" : null;
        }

        /// <summary>The fields a clause names. It may depend on nothing that somebody can change without writing one of them.</summary>
        private static IEnumerable<IFieldSymbol> Named(IInvocationOperation clause, INamedTypeSymbol type, System.Action<Location, string> problem)
        {
            var fields = new List<IFieldSymbol>();
            foreach (var op in clause.Arguments[0].Value.DescendantsAndSelf())
            {
                switch (op)
                {
                    case IFieldReferenceOperation { ConstantValue.HasValue: true }:
                        break;

                    case IFieldReferenceOperation { Instance: IInstanceReferenceOperation, Field: { DeclaredAccessibility: Accessibility.Private } field }
                        when SymbolEqualityComparer.Default.Equals(field.ContainingType, type):
                        fields.Add(field);
                        if (!IsValue(field.Type) && op.Parent is not IFieldReferenceOperation && !OnlyTheReference(op))
                        {
                            problem(op.Syntax.GetLocation(), "of '" + field.Name + "' it can say only whether it is null, and of an array how long it is; the rest can change without a write to a field of the class");
                        }

                        break;

                    case IFieldReferenceOperation:
                    case IPropertyReferenceOperation { Instance: IInstanceReferenceOperation }:
                        problem(op.Syntax.GetLocation(), "'" + op.Syntax + "' is no private field of the object; Spec.Always names only those");
                        break;
                }
            }

            return fields;
        }

        /// <summary>A number, a bool, an enum, a string, or a <c>Nullable</c> of one: nothing in it can change.</summary>
        private static bool IsValue(ITypeSymbol type)
            => ContractBinder.MapType(type) != null || ContractBinder.FloatingType(type) != null || ContractBinder.IsText(type) || ContractBinder.OptionalValue(type) != null;

        private static bool OnlyTheReference(IOperation op)
        {
            var user = op.Parent;
            while (user is IConversionOperation or IParenthesizedOperation)
            {
                user = user.Parent;
            }

            return user is IBinaryOperation { OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } or IIsPatternOperation { Pattern: IConstantPatternOperation or INegatedPatternOperation { Pattern: IConstantPatternOperation } }
                or IPropertyReferenceOperation { Property: { Name: "Length", ContainingType.SpecialType: SpecialType.System_Array } }
                || user is IArgumentOperation { Parent: IInvocationOperation { TargetMethod: { Name: "ReferenceEquals", ContainingType.SpecialType: SpecialType.System_Object } } };
        }

        private static List<IMethodSymbol> Writers(Compilation compilation, INamedTypeSymbol type, IReadOnlyList<IFieldSymbol> fields, System.Action<Location, string> problem, CancellationToken cancellationToken)
        {
            var writers = new List<IMethodSymbol>(type.InstanceConstructors);
            foreach (var part in type.DeclaringSyntaxReferences.OrderBy(r => r.SyntaxTree.FilePath, System.StringComparer.Ordinal).ThenBy(r => r.Span.Start))
            {
                var model = compilation.GetSemanticModel(part.SyntaxTree);
                foreach (var name in part.GetSyntax(cancellationToken).DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => fields.Any(f => f.Name == n.Identifier.ValueText)))
                {
                    if (!fields.Contains(model.GetSymbolInfo(name, cancellationToken).Symbol as IFieldSymbol, SymbolEqualityComparer.Default) || !IsWritten(name, out var ofThis))
                    {
                        continue;
                    }

                    var writer = model.GetEnclosingSymbol(name.SpanStart, cancellationToken) as IMethodSymbol;
                    if (!ofThis)
                    {
                        problem(name.GetLocation(), "'" + name + "' is written here for an object that need not be 'this', or by reference; only a method of the object itself can write it, by an assignment");
                    }
                    else if (writer is null || !SymbolEqualityComparer.Default.Equals(writer.ContainingType, type) || !(AttributeContracts.CanCarryARule(writer)))
                    {
                        problem(name.GetLocation(), "'" + name + "' is written here outside of a constructor, a method or an accessor; no rule can be proven for this place");
                    }
                    else if (!writers.Contains(writer, SymbolEqualityComparer.Default))
                    {
                        writers.Add(writer);
                    }
                }
            }

            return writers;
        }

        /// <summary>Whether the name is the target of a write. The scan of the DLL finds what this does not see (<c>ClassWrites</c>).</summary>
        /// <param name="ofThis">Whether it is an assignment to the field of <c>this</c>.</param>
        private static bool IsWritten(IdentifierNameSyntax name, out bool ofThis)
        {
            ExpressionSyntax place = name;
            ofThis = !(name.Parent is AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax { RawKind: (int)SyntaxKind.ObjectInitializerExpression } } inside && inside.Left == name);
            if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
            {
                (place, ofThis) = (access, access.Expression is ThisExpressionSyntax);
            }

            while (place.Parent is ParenthesizedExpressionSyntax or PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
            {
                place = (ExpressionSyntax)place.Parent;
            }

            switch (place.Parent)
            {
                case AssignmentExpressionSyntax assignment when assignment.Left == place:
                case PostfixUnaryExpressionSyntax:
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.PreIncrementExpression or (int)SyntaxKind.PreDecrementExpression }:
                    return true;

                case ArgumentSyntax { Parent: TupleExpressionSyntax tuple }:
                    return IsTarget(tuple);

                case ArgumentSyntax argument when argument.RefKindKeyword.RawKind is (int)SyntaxKind.RefKeyword or (int)SyntaxKind.OutKeyword:
                case RefExpressionSyntax:
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.AddressOfExpression }:
                    ofThis = false;
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>Whether a tuple is what an assignment writes to.</summary>
        private static bool IsTarget(TupleExpressionSyntax tuple) => tuple.Parent switch
        {
            AssignmentExpressionSyntax assignment => assignment.Left == tuple,
            ArgumentSyntax { Parent: TupleExpressionSyntax outer } => IsTarget(outer),
            _ => false,
        };
    }
}
