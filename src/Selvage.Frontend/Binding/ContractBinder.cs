namespace Selvage.Frontend.Binding
{
    /// <summary>A bound rule together with its source location. The source location is purely diagnostic information.</summary>
    public sealed class BoundRule
    {
        public BoundRule(IrRule rule, Location location, IMethodSymbol targetSymbol, IReadOnlyList<(IrExpr Condition, Location Location)>? postconditions = null, IReadOnlyList<Location>? throws = null)
        {
            Rule = rule; Location = location; TargetSymbol = targetSymbol; Postconditions = postconditions ?? []; Throws = throws ?? [];
        }

        /// <summary>Where the conditions of <see cref="IrRule.Throws"/> are written.</summary>
        public IReadOnlyList<Location> Throws { get; }

        /// <summary>For a rule about objects: every postcondition with the place where it is written.</summary>
        public IReadOnlyList<(IrExpr Condition, Location Location)> Postconditions { get; }

        public IrRule Rule { get; }
        public Location Location { get; }
        public IMethodSymbol TargetSymbol { get; }
    }

    public sealed class BindingResult
    {
        public BindingResult(ImmutableArray<BoundRule> rules, ImmutableArray<Diagnostic> diagnostics)
            : this(rules, diagnostics, ImmutableArray<DeclaredRule>.Empty)
        {
        }

        public BindingResult(ImmutableArray<BoundRule> rules, ImmutableArray<Diagnostic> diagnostics, ImmutableArray<DeclaredRule> declared)
        {
            Rules = rules; Diagnostics = diagnostics; Declared = declared;
        }

        /// <summary>All rules declared on methods via attribute, including named statements without a contract.</summary>
        public ImmutableArray<DeclaredRule> Declared { get; }

        public ImmutableArray<BoundRule> Rules { get; }
        public ImmutableArray<Diagnostic> Diagnostics { get; }

        /// <summary>
        /// SEL1017 for every use of <c>Verify.For</c>. If a method carries <c>[Verify]</c>, they stand in <see cref="Diagnostics"/> as well.
        /// Without one the project can be a contract project; only the caller knows whether it is read as such.
        /// </summary>
        public ImmutableArray<Diagnostic> Chains { get; internal set; } = ImmutableArray<Diagnostic>.Empty;
    }

    /// <summary>
    /// Reads rules from the resolved operations of a contract project (LS-14).
    /// Rule calls are recognized exclusively by the API symbols of Selvage.Contracts,
    /// never by name alone. The contract program is not executed.
    /// </summary>
    public static class ContractBinder
    {
        private const string ContractsNamespace = "Selvage.Contracts";

        public static BindingResult Bind(Compilation compilation, CancellationToken cancellationToken = default)
            => Bind(compilation, floatingPoint: false, cancellationToken);

        /// <summary>Opt into floating-point clauses for program proofs (issue 351).</summary>
        public static BindingResult Bind(Compilation compilation, bool floatingPoint, CancellationToken cancellationToken = default)
        {
            var rules = ImmutableArray.CreateBuilder<BoundRule>();
            var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();

            var chains = Chains(compilation, cancellationToken).ToImmutableArray();

            var marked = AttributeContracts.Read(compilation, diagnostics.Add, floatingPoint, cancellationToken);
            rules.AddRange(marked.Bound);
            foreach (var tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>().Where(MayBeRuleCall))
                {
                    if (model.GetOperation(node, cancellationToken) is IInvocationOperation invocation && IsRuleCall(invocation)
                        && BindRule(invocation, diagnostics.Add) is { } bound)
                    {
                        rules.Add(bound);
                    }
                }
            }

            foreach (var group in rules.GroupBy(r => r.Rule.Id, System.StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                foreach (var duplicate in group)
                {
                    diagnostics.Add(Diagnostic.Create(SelDiagnostics.DuplicateRuleId, duplicate.Location, group.Key));
                }
            }

            var unique = rules.GroupBy(r => r.Rule.Id, System.StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.First())
                .OrderBy(r => r.Rule.Id, System.StringComparer.Ordinal).ToImmutableArray();
            foreach (var group in marked.Declared.GroupBy(r => r.Id, System.StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                foreach (var duplicate in group)
                {
                    if (!diagnostics.Any(d => d.Id == SelDiagnostics.DuplicateRuleId.Id && d.Location == duplicate.Location))
                    {
                        diagnostics.Add(Diagnostic.Create(SelDiagnostics.DuplicateRuleId, duplicate.Location, group.Key));
                    }
                }
            }

            // The required set is made of the marked methods, so next to one a chain would be bound and then dropped without a word.
            if (marked.Declared.Length > 0)
            {
                diagnostics.AddRange(chains);
            }

            return new BindingResult(unique, diagnostics.Distinct().ToImmutableArray(), marked.Declared) { Chains = chains };
        }

        /// <summary>Every use of <c>Verify.For</c>, called or as a method group, whether a rule follows it or not.</summary>
        private static IEnumerable<Diagnostic> Chains(Compilation compilation, CancellationToken cancellationToken)
            => from tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal)
               from name in tree.GetRoot(cancellationToken).DescendantNodes().OfType<SimpleNameSyntax>()
                   // The name is only a cheap filter before the semantic model is asked; the symbol decides.
               where name.Identifier.ValueText == "For" && compilation.GetSemanticModel(tree).GetSymbolInfo(name, cancellationToken).Symbol is IMethodSymbol method
                   && IsContractsType(method.ContainingType, "Verify")
               select Diagnostic.Create(SelDiagnostics.MisplacedChain, (name.Parent as MemberAccessExpressionSyntax ?? (SyntaxNode)name).GetLocation());

        /// <summary>
        /// Whether the call can be one of a method named <c>Rule</c>. The name is only a cheap filter before the semantic model
        /// is asked; the symbol decides. A call without a readable name is let through, because a rule dropped here would be
        /// gone without a diagnostic.
        /// </summary>
        private static bool MayBeRuleCall(InvocationExpressionSyntax call) => call.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == "Rule",
            MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText == "Rule",
            SimpleNameSyntax name => name.Identifier.ValueText == "Rule",
            _ => true,
        };

        /// <summary>True for <c>MethodTarget&lt;...&gt;.Rule(string)</c> from Selvage.Contracts.</summary>
        public static bool IsRuleCall(IInvocationOperation invocation)
            => invocation.TargetMethod.Name == "Rule" && IsContractsType(invocation.TargetMethod.ContainingType, "MethodTarget");

        private static bool IsContractsType(INamedTypeSymbol? type, string name)
            => type != null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == ContractsNamespace
               && type.ContainingAssembly?.Name == ContractsNamespace;

        /// <summary>Binds the rule whose chain starts at the given <c>Rule</c> call.</summary>
        public static BoundRule? BindRule(IInvocationOperation ruleCall, System.Action<Diagnostic> report)
        {
            var location = ruleCall.Syntax.GetLocation();
            var errors = false;
            void Report(Diagnostic d)
            {
                errors = true;
                report(d);
            }

            // 1. Rule ID: must be a literal so that it is fixed without execution.
            var idArgument = ruleCall.Arguments[0].Value;
            var id = idArgument is ILiteralOperation && idArgument.ConstantValue.HasValue ? idArgument.ConstantValue.Value as string : null;
            if (id is null)
            {
                Report(Diagnostic.Create(SelDiagnostics.InvalidRuleId, idArgument.Syntax.GetLocation(), ""));
                id = "?";
            }
            else if (!SelvageRuleId.IsValid(id))
            {
                Report(Diagnostic.Create(SelDiagnostics.InvalidRuleId, idArgument.Syntax.GetLocation(), ": '" + id + "'"));
            }

            // 2. Target method: Verify.For(<static method group>).
            IMethodSymbol? target = null;
            if (ruleCall.Instance is IInvocationOperation forCall && forCall.TargetMethod.Name == "For"
                && IsContractsType(forCall.TargetMethod.ContainingType, "Verify"))
            {
                var argument = Unwrap(forCall.Arguments[0].Value);
                if (argument is IDelegateCreationOperation creation && creation.Target is IMethodReferenceOperation reference)
                {
                    target = reference.Method;
                }
                else
                {
                    Report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, forCall.Arguments[0].Syntax.GetLocation(), id,
                        "Verify.For expects a static method group directly, not a lambda expression and not a variable"));
                }
            }
            else
            {
                Report(Diagnostic.Create(SelDiagnostics.IncompleteRule, location, id, "Rule must directly follow Verify.For(...)"));
            }

            IrTarget? irTarget = null;
            if (target != null)
            {
                irTarget = BindTarget(target, id, ruleCall.Instance!.Syntax.GetLocation(), false, Report);
            }

            // 3. Clauses: the call chain above Rule.
            IOperation current = ruleCall;
            IAnonymousFunctionOperation? requires = null, ensures = null;
            while (current.Parent is IInvocationOperation next && ReferenceEquals(next.Instance, current)
                   && IsContractsType(next.TargetMethod.ContainingType, "RuleBuilder"))
            {
                var lambda = Unwrap(next.Arguments[0].Value) as IAnonymousFunctionOperation;
                if (lambda is null)
                {
                    Report(Diagnostic.Create(SelDiagnostics.UnsupportedConstruct, next.Arguments[0].Syntax.GetLocation(), id, "predicate is not a lambda expression"));
                }
                else if (next.TargetMethod.Name == "Requires")
                {
                    if (requires != null)
                    {
                        Report(Diagnostic.Create(SelDiagnostics.IncompleteRule, next.Syntax.GetLocation(), id, "Requires is specified more than once"));
                    }

                    requires = lambda;
                }
                else if (next.TargetMethod.Name == "Ensures")
                {
                    if (ensures != null)
                    {
                        Report(Diagnostic.Create(SelDiagnostics.IncompleteRule, next.Syntax.GetLocation(), id, "Ensures is specified more than once"));
                    }

                    ensures = lambda;
                }

                current = next;
            }

            if (ensures is null && !errors)
            {
                Report(Diagnostic.Create(SelDiagnostics.IncompleteRule, location, id, "the postcondition (Ensures) is missing"));
            }

            if (irTarget is null)
            {
                return null;
            }

            var translator = new ExpressionTranslator(id, irTarget, Report);
            var pre = requires is null ? null : translator.TranslateLambda(requires, false);
            var post = ensures is null ? null : translator.TranslateLambda(ensures, true);
            if (errors || post is null || (requires != null && pre is null))
            {
                return null;
            }

            var rule = new IrRule(id, irTarget, pre, post);
            var typeErrors = IrTypeChecker.Check(rule);
            if (typeErrors.Count > 0)
            {
                // Should not happen after a successful translation; but if it does, never silently.
                Report(Diagnostic.Create(SelDiagnostics.UnsupportedConstruct, location, id, string.Join("; ", typeErrors)));
                return null;
            }

            return new BoundRule(rule, location, target!);
        }

        /// <summary>Target of a rule declared via attribute; <c>null</c> if the method lies outside the profile.</summary>
        public static IrTarget? TargetOf(IMethodSymbol method, System.Action<string>? problem = null)
            => BindTarget(method, "?", Location.None, true, d => problem?.Invoke(d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)), floatingPoint: true);

        private static IrTarget? BindTarget(IMethodSymbol method, string id, Location location, bool objects, System.Action<Diagnostic> report, bool floatingPoint = false)
        {
            if (SignatureProfile.Types(method, objects, floatingPoint) is { } problem)
            {
                report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, location, id, problem));
                return null;
            }

            IrSlot Read(ITypeSymbol type) => floatingPoint && FloatingType(type) is { } scalar ? IrSlot.Of(scalar) : Slot(type);
            return new IrTarget(method.ContainingAssembly.Name, MetadataName(method.ContainingType), method.MetadataName, !method.IsStatic, method.Parameters.Select(p => Read(p.Type)).ToList(),
                method.ReturnsVoid ? IrSlot.Void : Read(method.ReturnType));
        }

        /// <summary>The type of the entries of an array, of a list or of what stands behind <c>IEnumerable</c>; null for any other type.</summary>
        internal static ITypeSymbol? EntryType(ITypeSymbol? type)
            => type is IArrayTypeSymbol { IsSZArray: true } array ? array.ElementType : IsList(type) || IsEnumerable(type) || IsImmutable(type) ? ((INamedTypeSymbol)type!).TypeArguments[0] : null;

        /// <summary>True for <c>IEnumerable</c> with a type argument. Only a parameter of this type is a list in the model (ADR-77): in a field there can be a query, which calls its functions whenever somebody reads it.</summary>
        internal static bool IsEnumerable(ITypeSymbol? type) => type is INamedTypeSymbol { OriginalDefinition: { SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T } };

        /// <summary>True for the <c>ImmutableArray</c> of .NET (ADR-77). A rule speaks about it as about the array in it.</summary>
        internal static bool IsImmutable(ITypeSymbol? type)
            => type is INamedTypeSymbol { MetadataName: "ImmutableArray`1", TypeKind: TypeKind.Struct, ContainingType: null } array
                && array.ContainingNamespace.ToDisplayString() == "System.Collections.Immutable" && array.DeclaringSyntaxReferences.IsEmpty;

        /// <summary>True for the <c>List</c> of .NET and the two interfaces that read one (ADR-61). An assembly can have a class of the same name; the extractor decides from the metadata where it comes from.</summary>
        internal static bool IsList(ITypeSymbol? type)
            => type is INamedTypeSymbol { MetadataName: "List`1" or "IReadOnlyList`1" or "IReadOnlyCollection`1", ContainingType: null } list
                && list.ContainingNamespace.ToDisplayString() == "System.Collections.Generic" && list.DeclaringSyntaxReferences.IsEmpty;

        /// <summary>
        /// True for the <c>HashSet</c> and the <c>Dictionary</c> of .NET and the two interfaces that read them (ADR-62). A rule can only ask for a key.
        /// </summary>
        internal static bool IsKeyed(ITypeSymbol? type)
            => type is INamedTypeSymbol { MetadataName: "HashSet`1" or "IReadOnlySet`1" or "Dictionary`2" or "IReadOnlyDictionary`2", ContainingType: null } keyed
                && keyed.ContainingNamespace.ToDisplayString() == "System.Collections.Generic" && keyed.DeclaringSyntaxReferences.IsEmpty;

        /// <summary>Whether such a type has keys the model has a number for, and values the signature can name.</summary>
        internal static bool HasKeys(ITypeSymbol? type, IMethodSymbol method)
            => IsKeyed(type) && ((INamedTypeSymbol)type!).TypeArguments is var arguments && IsKey(arguments[0], method)
                && arguments.Skip(1).All(v => MapType(v) is not null ? Outside("", v, method) is null : Outside("", v, method, true) is null && OptionalValue(v) is null);

        internal static bool IsKey(ITypeSymbol type, IMethodSymbol method)
            => IsText(type) || type.SpecialType == SpecialType.System_Char || (MapType(type) is not null and not IrType.BigInteger && Outside("", type, method) is null);

        /// <summary>A string is a value about which a rule can only ask whether it is null or equal to another one (ADR-21).</summary>
        internal static bool IsText(ITypeSymbol? type) => type?.SpecialType == SpecialType.System_String;

        private const string OptionalPrefix = "System.Nullable`1<";

        /// <summary>For a <c>Nullable</c> of a type the profile has as a value: that type; null for any other type (ADR-20), also for one of <c>BigInteger</c> or <c>decimal</c>.</summary>
        internal static ITypeSymbol? OptionalValue(ITypeSymbol? type)
            => type is INamedTypeSymbol { OriginalDefinition: { SpecialType: SpecialType.System_Nullable_T } } optional && MapType(optional.TypeArguments[0]) is not null and not IrType.BigInteger and not IrType.Decimal ? optional.TypeArguments[0] : null;

        /// <summary>The field that holds the value. Its class is named with the integer behind an enum, as the extractor does it.</summary>
        internal static IrField OptionalField(ITypeSymbol value) => new IrField(OptionalPrefix + (MapNumber(value)?.ClrName() ?? IrTarget.ClrName(IrType.Bool)) + ">", "value");

        private static IrSlot Slot(ITypeSymbol type)
        {
            if (IsKeyed(type))
            {
                return IrSlot.Class("System.Collections.Generic." + type.MetadataName + "<"
                    + string.Join(",", ((INamedTypeSymbol)type).TypeArguments.Select(a => a.SpecialType == SpecialType.System_Char ? "System.Char" : Slot(a).Name)) + ">");
            }

            var name = type.TypeKind == TypeKind.Enum ? MetadataName((INamedTypeSymbol)type) : null;
            return EntryType(type) is { } entry ? IsImmutable(type) ? IrSlot.Immutable(Slot(entry)) : type is INamedTypeSymbol ? IrSlot.List(Slot(entry), "System.Collections.Generic." + type.MetadataName + "<") : IrSlot.Array(Slot(entry)) : MapNumber(type) is { } number ? IrSlot.Of(number, name) : MapType(type) is { } scalar ? IrSlot.Of(scalar)
                : OptionalValue(type) is { } value ? IrSlot.Class(OptionalPrefix + Slot(value).Name + ">") : IrSlot.Class(NameOf((INamedTypeSymbol)type));
        }

        /// <summary>
        /// Why a method cannot carry a rule in the type it stands in; <c>null</c> if it can. An instance method needs a class: in a struct C# lets
        /// no lambda read <c>this</c>, so a clause could not say anything about it. A static method can stand in a struct or an interface as well,
        /// but nothing in a <c>ref struct</c> can carry a rule (ADR-23).
        /// </summary>
        internal static string? NoHome(IMethodSymbol method)
        {
            var type = method.ContainingType;
            if (type.TypeKind == TypeKind.Extension)
            {
                return "a member of an extension block is outside the profile; an ordinary static method can carry the rule";
            }

            if (type.IsRefLikeType)
            {
                // Static or not: the advice for other structs would lead to the next refusal.
                return "'" + type.ToDisplayString() + "' is a ref struct; .NET does not call its methods by reflection, so no run could refute the rule";
            }

            return method.IsStatic || IsObjectClass(type, method.ContainingAssembly) ? null
                : "'" + type.ToDisplayString() + "' is not a class; instance methods of structs and interfaces are outside the profile"
                    + (type.TypeKind == TypeKind.Struct ? ": in a struct no lambda can read 'this' (CS1673), so no clause could speak about it. A static method or getter can carry a rule" : "");
        }

        /// <summary>A type whose values are objects of the model: a class or a struct of this assembly.</summary>
        internal static bool IsObject(ITypeSymbol? type, IAssemblySymbol assembly) => IsObjectClass(type, assembly) || IsStruct(type, assembly);

        /// <summary>A struct the model describes: one declared in this assembly and without type parameters (ADR-23), or a tuple (ADR-78). The extractor refuses what only the DLL shows.</summary>
        internal static bool IsStruct(ITypeSymbol? type, IAssemblySymbol assembly)
            => IsTuple(type) || (type is INamedTypeSymbol { TypeKind: TypeKind.Struct, IsRefLikeType: false, IsTupleType: false } value && IsDeclared(value, assembly));

        /// <summary>A tuple with the number of parts the model describes (ADR-78). What the parts hold says <see cref="Outside"/>.</summary>
        internal static bool IsTuple(ITypeSymbol? type) => type is INamedTypeSymbol { IsTupleType: true, TupleElements: { Length: >= 2 and <= 7 } };

        /// <summary>A list, an <c>ImmutableArray</c> or what stands behind <c>IEnumerable</c> with structs or tuples in it. An array of them is not described: the instructions that read its entries are not (ADR-77).</summary>
        internal static bool HasStructs(ITypeSymbol? type, IMethodSymbol method)
            => (IsList(type) || IsEnumerable(type) || IsImmutable(type)) && EntryType(type) is { } entry && IsStruct(entry, method.ContainingAssembly) && Outside("", entry, method, true) is null;

        /// <summary>Why a tuple cannot hold a value of the type; null if it can. What a parameter can have can stand there.</summary>
        private static string? Part(ITypeSymbol type, IMethodSymbol method)
            => IsComparedArray(type, method) || HasEntries(type, method) || HasKeys(type, method) ? null : Outside("", type, method, true);

        /// <summary>The name of a type as the DLL has it. That of a tuple says the types of its parts; what the source text calls them is no part of the type.</summary>
        internal static string NameOf(INamedTypeSymbol type)
            => IsTuple(type) ? "System.ValueTuple`" + type.TupleElements.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "<" + string.Join(",", type.TupleElements.Select(p => Slot(p.Type).Name)) + ">" : MetadataName(type);

        /// <summary>The field as the DLL names it: a part of a tuple has the number of its place there and not the name of the source text.</summary>
        internal static IrField FieldOf(IFieldSymbol field) => new IrField(NameOf(field.ContainingType), (field.CorrespondingTupleField ?? field).MetadataName);

        /// <summary>A class whose objects the model describes: declared in this assembly, without type parameters, and no delegate.</summary>
        internal static bool IsObjectClass(ITypeSymbol? type, IAssemblySymbol assembly)
        {
            return type is INamedTypeSymbol { TypeKind: TypeKind.Class, IsStatic: false } named && IsDeclared(named, assembly);
        }

        /// <summary>Whether the assembly declares the type and neither it nor a type around it has type parameters.</summary>
        private static bool IsDeclared(INamedTypeSymbol type, IAssemblySymbol assembly)
        {
            if (!SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, assembly))
            {
                return false;
            }

            for (var outer = type; outer != null; outer = outer.ContainingType)
            {
                if (outer.IsGenericType)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// An array or a list whose entries the model describes (ADR-10, ADR-14): of int, long, an enum over them or a class of the assembly. An array of a class that
        /// can have derived ones could itself be one of a derived class, so there the class is sealed.
        /// </summary>
        internal static bool IsComparedArray(ITypeSymbol? type, IMethodSymbol method)
            => EntryType(type) is { } element
                && (MapType(element) is not null ? MapNumber(element) is IrNumber.Int32 or IrNumber.Int64 && Outside("", element, method) is null : (element.IsSealed || type is INamedTypeSymbol) && IsObjectClass(element, method.ContainingAssembly));

        /// <summary>An array or a list whose length and entries a clause can name (ADR-29, ADR-61). A list has entries of int, long, an enum over them, string or a class of the assembly.</summary>
        internal static bool HasEntries(ITypeSymbol? type, IMethodSymbol method)
            => IsArray(type, method) || (IsList(type) && (IsText(EntryType(type)) || IsComparedArray(type, method))) || (!IsEnumerable(type) && HasStructs(type, method));

        /// <summary>
        /// An array whose length and entries a clause can name (ADR-29): of bool, an integer type, an enum over one, string or a sealed class of the assembly. An array of
        /// <c>sbyte</c> or <c>short</c> is not described, because it can be one of <c>byte</c> or <c>ushort</c>. An <c>ImmutableArray</c> has the same entries, and those of a class that is not sealed too, because nothing stores into it.
        /// </summary>
        internal static bool IsArray(ITypeSymbol? type, IMethodSymbol method)
            => (type is IArrayTypeSymbol { IsSZArray: true } || IsImmutable(type)) && EntryType(type) is { } element
                && !IsBigInteger(element) && !IsDecimal(element) && (IsText(element) || (MapType(element) is not null ? MapNumber(element) is not (IrNumber.SByte or IrNumber.Int16) && Outside("", element, method) is null
                    : (element.IsSealed || type is INamedTypeSymbol) && IsObjectClass(element, method.ContainingAssembly)));

        /// <summary>
        /// Binds the rule of a method with <c>[Verify]</c>. Its clauses are read where they stand in the method, because only there the names
        /// in them mean what the user meant and private fields are accessible.
        /// </summary>
        /// <param name="workflow">For a method with <c>[Transition]</c>; its conditions are filled in.</param>
        /// <param name="ofClass">What holds for every object of the class.</param>
        internal static BoundRule? BindMethod(IMethodSymbol method, string id, Location location, IEnumerable<IOperation?> clauses, Workflow? workflow, System.Action<Diagnostic> report, bool floatingPoint = false, ClassRule? ofClass = null)
        {
            if (BindTarget(method, method.Name, location, true, report, floatingPoint) is not { } target)
            {
                return null;
            }

            var translator = new ObjectTranslator(method.Name, target, method, report, floatingPoint);
            if (target.IsScalar)
            {
                // The rule stays one on values alone: its inputs are the parameters in their order.
                translator.ObserveParameters();
            }

            var throws = new List<(IrThrow Clause, Location Location)>();
            // A struct is an object in the model, and it is never null.
            IrExpr? requires = translator.Structs(), ensures = null;
            var postconditions = new List<(IrExpr, Location)>();
            var complete = true;
            static IrExpr Both(IrExpr? all, IrExpr one) => all is null ? one : IrExpr.Binary(IrOp.And, IrType.Bool, false, all, one);
            var written = clauses.ToList();
            if (method.MethodKind == MethodKind.Constructor && translator.Untouched() is { } untouched)
            {
                requires = requires is null ? untouched : Both(requires, untouched);
            }

            foreach (var standing in ofClass?.HoldsAtStartOf(method) == true ? ofClass.Clauses : [])
            {
                var condition = translator.TranslateStanding(standing, atEnd: false);
                complete &= condition != null;
                requires = condition is null ? requires : Both(requires, condition);
            }

            if (workflow != null)
            {
                // The bounds of the numbers and Spec.State come first, and what Spec.Step says is returned, wherever the two are written.
                foreach (var clause in written.OfType<IInvocationOperation>().ToList())
                {
                    if (clause.TargetMethod.Name is not ("State" or "Step"))
                    {
                        continue;
                    }

                    written.Remove(clause);
                    var part = translator.TranslateClause(clause);
                    complete &= part != null;
                    (workflow.Valid, workflow.Next) = clause.TargetMethod.Name == "State" ? (part, workflow.Next) : (workflow.Valid, part);
                }

                requires = workflow.Bounds();
                requires = workflow.Valid is null ? requires : Both(requires, workflow.Valid);
                if (workflow.Next != null)
                {
                    ensures = IrExpr.Binary(IrOp.Eq, IrType.Bool, false, IrExpr.Result(IrType.Int32), workflow.Next);
                    postconditions.Add((ensures, workflow.Step));
                }
            }

            foreach (var clause in written)
            {
                if (translator.TranslateClause(clause) is not { } condition)
                {
                    complete = false;
                }
                else if (((IInvocationOperation)clause!).TargetMethod.Name == "Requires")
                {
                    requires = Both(requires, condition);
                }
                else if (((IInvocationOperation)clause).TargetMethod is { Name: "Throws" } named)
                {
                    throws.Add((new IrThrow(named.TypeArguments[0].ToDisplayString(), condition), ((IInvocationOperation)clause).Arguments[0].Syntax.GetLocation()));
                }
                else
                {
                    postconditions.Add((condition, ((IInvocationOperation)clause).Arguments[0].Syntax.GetLocation()));
                    ensures = Both(ensures, condition);
                }
            }

            foreach (var standing in complete && ofClass?.IsKeptBy(method) == true ? ofClass.Clauses : [])
            {
                if (translator.TranslateStanding(standing, atEnd: true) is not { } condition)
                {
                    complete = false;
                    continue;
                }

                postconditions.Add((condition, standing.Arguments[0].Syntax.GetLocation()));
                ensures = Both(ensures, condition);
            }

            if (ExpressionTranslator.IsTooDeep(requires) || ExpressionTranslator.IsTooDeep(ensures))
            {
                report(ExpressionTranslator.TooManyClauses(location, method.Name));
                return null;
            }

            if (!complete)
            {
                return null;
            }

            if (translator.Entries() is { } entries)
            {
                requires = requires is null ? entries : Both(requires, entries);
            }

            var rule = new IrRule(id, target, requires, ensures ?? IrExpr.Bool(true), target.IsScalar ? null : translator.Observations, throws.Select(t => t.Clause).ToList(), translator.Storage);
            return IrTypeChecker.Check(rule) is { Count: 0 } ? new BoundRule(rule, location, method, postconditions, throws.Select(t => t.Location).ToList()) : throw new System.InvalidOperationException("The bound rule " + id + " is not well typed.");
        }

        /// <summary>
        /// Why a type cannot stand in the signature of a rule; <c>null</c> if it can. An enum is an
        /// integer of its underlying type and may hold any value of it, not only the named ones. It
        /// has to be declared in the same assembly or in one that is delivered next to it, because only the DLL
        /// that declares it states the underlying type.
        /// </summary>
        internal static string? Outside(string what, ITypeSymbol type, IMethodSymbol method, bool objects = false)
        {
            if (objects && type is INamedTypeSymbol { IsTupleType: true, TupleElements: { Length: >= 2 } } tuple)
            {
                return !IsTuple(type) ? what + type.ToDisplayString() + " is outside the profile: a tuple has two to seven parts there, and with more C# puts another tuple into the last one"
                    : tuple.TupleElements.Select(p => Part(p.Type, method) is { } problem ? what + type.ToDisplayString() + " is outside the profile because of its part " + p.Name + ": " + problem : null).FirstOrDefault(p => p != null);
            }

            if (objects && (IsText(type) || IsObject(type, method.ContainingAssembly)))
            {
                return null;
            }

            if (objects && OptionalValue(type) is { } optional)
            {
                return Outside(what, optional, method);
            }

            if (MapType(type) is null)
            {
                return what + type.ToDisplayString() + " is outside the profile (bool, an integer type, decimal, BigInteger, enum" + (objects ? ", Nullable<T> of these, string, non-generic class or struct of the same assembly, tuple of two to seven of these" : "") + (IsSequence(type) ? "; also an array of bool, byte, ushort, int, uint, long, ulong, an enum over them, string or a sealed class of the same assembly, an ImmutableArray<T> of these or of any class, struct or tuple of these, and as a parameter or a field a List<T>, IReadOnlyList<T> or IReadOnlyCollection<T> of int, long, an enum over them, string, a class or struct of the same assembly or a tuple, and as a parameter an IEnumerable<T> of these)" : ")");
            }

            return type.TypeKind == TypeKind.Enum && IsPlatform(type.ContainingAssembly, method)
                ? what + type.ToDisplayString() + " is an enum of .NET itself; only enums of the same assembly and of the DLLs delivered with it are in the profile"
                : null;
        }

        /// <summary>A type whose entries a rule could be meant to compare; for those the message names what is possible.</summary>
        private static bool IsSequence(ITypeSymbol type)
            => type.SpecialType != SpecialType.System_String && type.AllInterfaces.Concat(new[] { type as INamedTypeSymbol ?? type.BaseType }).OfType<INamedTypeSymbol>().Any(t => t.SpecialType == SpecialType.System_Collections_IEnumerable || t.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T);

        /// <summary>True for the assembly that declares <c>object</c> and those signed with the same key: they come with the runtime, not with the DLL.</summary>
        internal static bool IsPlatform(IAssemblySymbol assembly, IMethodSymbol method)
        {
            var root = (ITypeSymbol)method.ContainingType;
            while (root.BaseType is { } next)
            {
                root = next;
            }

            var core = root.ContainingAssembly;
            return SymbolEqualityComparer.Default.Equals(assembly, core)
                || (!core.Identity.PublicKeyToken.IsDefaultOrEmpty && assembly.Identity.PublicKeyToken.SequenceEqual(core.Identity.PublicKeyToken));
        }

        /// <summary>The type itself, or the underlying type of an enum: in the DLL an enum value is just this integer.</summary>
        public static SpecialType Underlying(ITypeSymbol? type)
            => type is INamedTypeSymbol { EnumUnderlyingType: { } underlying } ? underlying.SpecialType : type?.SpecialType ?? SpecialType.None;

        /// <summary>A built-in conversion from or to an enum; it converts the underlying integers.</summary>
        public static bool IsEnumConversion(ITypeSymbol? from, ITypeSymbol? to)
            => BindingDecisions.IsEnumConversion(from?.TypeKind ?? TypeKind.Unknown, to?.TypeKind ?? TypeKind.Unknown);

        internal static IrType? FloatingType(ITypeSymbol? type) => type?.SpecialType switch
        {
            SpecialType.System_Single => IrType.Single,
            SpecialType.System_Double => IrType.Double,
            _ => null,
        };

        internal static IrType? MapType(ITypeSymbol? type) => IsBigInteger(type) ? IrType.BigInteger : IsDecimal(type) ? IrType.Decimal : BindingDecisions.TypeOf(Underlying(type));

        /// <summary>True for <c>decimal</c> (ADR-48).</summary>
        internal static bool IsDecimal(ITypeSymbol? type) => type?.SpecialType == SpecialType.System_Decimal;

        /// <summary>
        /// True for the <c>BigInteger</c> of .NET (ADR-36). An assembly can have a struct of the same name. The extractor never sees a type that only a
        /// clause uses, so it is decided here where the type comes from, by the same marks the extractor asks for in the metadata.
        /// </summary>
        internal static bool IsBigInteger(ITypeSymbol? type)
            => type is INamedTypeSymbol { Name: "BigInteger", TypeKind: TypeKind.Struct, IsGenericType: false, ContainingType: null } number
                && number.ContainingNamespace.ToDisplayString() == "System.Numerics" && number.DeclaringSyntaxReferences.IsEmpty
                && number.ContainingAssembly?.Identity is { Name: "System.Runtime.Numerics", Version: { Major: 10 or 11, Minor: 0, Build: 0, Revision: 0 }, CultureName: "", IsRetargetable: false } from
                && string.Concat(from.PublicKeyToken.Select(b => b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture))) == "b03f5f7f11d50a3a";

        /// <summary>The integer type, for an enum the one behind it; null for any other type, also for <c>BigInteger</c> and <c>decimal</c>.</summary>
        internal static IrNumber? MapNumber(ITypeSymbol? type) => BindingDecisions.NumberOf(Underlying(type));

        /// <summary>The names as the assembly has them. The default format writes '@' before a name that is a keyword of C#.</summary>
        private static readonly SymbolDisplayFormat Unescaped = new SymbolDisplayFormat(typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces);

        /// <summary>Metadata name with namespace, nested types with '/', the separator of ECMA-335 metadata.</summary>
        public static string MetadataName(INamedTypeSymbol type)
        {
            if (type.ContainingType != null)
            {
                return MetadataName(type.ContainingType) + "/" + type.MetadataName;
            }

            var ns = type.ContainingNamespace;
            return ns is null || ns.IsGlobalNamespace ? type.MetadataName : ns.ToDisplayString(Unescaped) + "." + type.MetadataName;
        }

        internal static IOperation Unwrap(IOperation operation)
        {
            while (true)
            {
                if (operation is IConversionOperation conversion && !conversion.Conversion.IsUserDefined
                    && (conversion.Operand is IAnonymousFunctionOperation || conversion.Operand is IDelegateCreationOperation || conversion.Operand is IMethodReferenceOperation))
                {
                    operation = conversion.Operand;
                }
                else if (operation is IDelegateCreationOperation creation && creation.Target is IAnonymousFunctionOperation lambda)
                {
                    operation = lambda;
                }
                else if (operation is IParenthesizedOperation parenthesized)
                {
                    operation = parenthesized.Operand;
                }
                else
                {
                    return operation;
                }
            }
        }
    }

    /// <summary>Translates a bound lambda body node by node into the contract representation.</summary>
    internal class ExpressionTranslator
    {
        /// <summary>The most terms of an expression (ADR-44).</summary>
        internal const int MaxTerms = 4096;

        protected readonly string _rule;
        protected readonly IrTarget _target;
        protected readonly System.Action<Diagnostic> _report;
        private readonly Dictionary<ISymbol, IrExpr> _parameters = new Dictionary<ISymbol, IrExpr>(SymbolEqualityComparer.Default);

        public ExpressionTranslator(string rule, IrTarget target, System.Action<Diagnostic> report)
        {
            _rule = rule; _target = target; _report = report;
        }

        /// <summary>
        /// How many levels a condition may have. Every level is a call inside a call for all code that reads it, and .NET ends a process whose stack is used up without a word.
        /// Lean gives up between 200 and 250 (ADR-72).
        /// </summary>
        internal const int MostLevels = 500;

        /// <summary>Whether a tree has more than <see cref="MostLevels"/> levels. It goes level by level and needs no stack, and it looks once at what several parents of a level share.</summary>
        internal static bool IsTooDeep<T>(T root, System.Func<T, IEnumerable<T>> children)
            where T : class
        {
            var level = new List<T> { root };
            for (var levels = 1; levels <= MostLevels; levels++)
            {
                level = level.SelectMany(children).Distinct().ToList();
                if (level.Count == 0)
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool IsTooDeep(IrExpr? condition) => condition != null && IsTooDeep(condition, e => e.Children);

        /// <summary>That several clauses, each of which may be read, are too many together.</summary>
        internal static Diagnostic TooManyClauses(Location location, string rule)
            => Diagnostic.Create(SelDiagnostics.UnsupportedConstruct, location, rule, Inv($"more than {MostLevels} clauses and operations inside each other"));

        /// <summary>A condition from its first operation on. Everything that reads one comes in here.</summary>
        protected IrExpr? TranslateWhole(IOperation op)
        {
            // The operations first, because the translation itself goes down level by level. A few of them, such as Math.Clamp, become several levels.
            if (!IsTooDeep(op, o => o.ChildOperations))
            {
                var condition = Translate(op);
                if (!IsTooDeep(condition))
                {
                    return condition;
                }
            }

            Unsupported(op.Syntax, Inv($"a condition with more than {MostLevels} operations inside each other"));
            return null;
        }

        private static string Inv(System.FormattableString text) => System.FormattableString.Invariant(text);

        // ADR-44. Only the integer overloads on the same core library as the primitive result type.
        internal static bool IsIntegerMath(IMethodSymbol method)
            => method.IsStatic && method.Name is "Min" or "Max" or "Clamp"
                && method.ContainingType is { Name: "Math", ContainingType: null, IsGenericType: false } math
                && math.ContainingNamespace.ToDisplayString() == "System"
                && ContractBinder.MapNumber(method.ReturnType) != null && method.ReturnType.SpecialType != SpecialType.None
                && SymbolEqualityComparer.Default.Equals(math.ContainingAssembly, method.ReturnType.ContainingAssembly)
                && method.Parameters.Length == (method.Name == "Clamp" ? 3 : 2)
                && method.Parameters.All(p => p.Type.SpecialType == method.ReturnType.SpecialType);

        private IrExpr? IntegerMath(IInvocationOperation call)
        {
            var args = call.Arguments.OrderBy(a => a.Parameter!.Ordinal).ToArray();
            if (Translate(args[0].Value) is not { } x || Translate(args[1].Value) is not { } y)
            {
                return null;
            }

            IrExpr Choose(IrOp op, IrExpr a, IrExpr b, IrExpr yes, IrExpr no)
                => IrExpr.Cond(x.Type, IrExpr.Binary(op, IrType.Bool, false, a, b), yes, no);
            if (call.TargetMethod.Name != "Clamp")
            {
                return Choose(call.TargetMethod.Name == "Min" ? IrOp.Le : IrOp.Ge, x, y, x, y);
            }

            if (Translate(args[2].Value) is not { } z)
            {
                return null;
            }

            // In a clause every exception is a violation. Division by zero denotes that undefined
            // value in the existing IR, only in the branch with reversed bounds.
            var zero = IrExpr.Const(x.Type, "0");
            var invalid = IrExpr.Binary(IrOp.Div, x.Type, false, zero, zero);
            return Choose(IrOp.Gt, y, z, invalid, Choose(IrOp.Lt, x, y, y, Choose(IrOp.Gt, x, z, z, x)));
        }

        public IrExpr? TranslateLambda(IAnonymousFunctionOperation lambda, bool hasResult)
        {
            var expected = _target.Parameters.Count + (hasResult ? 1 : 0);
            if (lambda.Symbol.Parameters.Length != expected)
            {
                Unsupported(lambda.Syntax, "predicate with unexpected number of parameters");
                return null;
            }

            Name(lambda.Symbol, hasResult);

            var statements = lambda.Body.Operations;
            if (statements.Length != 1 || !(statements[0] is IReturnOperation ret) || ret.ReturnedValue is null)
            {
                Unsupported(lambda.Syntax, "predicate with statement block");
                return null;
            }

            var body = TranslateWhole(ret.ReturnedValue);
            if (body != null && body.Type != IrType.Bool)
            {
                Unsupported(ret.ReturnedValue.Syntax, "predicate without Bool result");
                return null;
            }

            return body;
        }

        /// <summary>The parameters a predicate may use: those of the target, and the return value as the last one if there is one.</summary>
        private void Name(IMethodSymbol owner, bool hasResult)
        {
            _parameters.Clear();
            foreach (var p in owner.Parameters)
            {
                _parameters[p] = hasResult && p.Ordinal == _target.Parameters.Count ? IrExpr.Result(_target.Returns) : IrExpr.Param(p.Ordinal, _target.Parameters[p.Ordinal]);
            }
        }

        /// <summary>The expression for an operation, or null after a diagnostic.</summary>
        protected IrExpr? Translate(IOperation op) => TranslateOne(op) is { } value && Fits(op, value) ? value : null;

        /// <summary>
        /// Refuses what has more than <see cref="MaxTerms"/> terms when it is written out. Some constructs use an operand more than once, and inside each other they multiply it at every step. Every operation passes
        /// here, so a construct that is added later does too.
        /// </summary>
        /// <param name="parts">What the operation became: one expression, or those that together say what a text or a <c>Nullable</c> is.</param>
        protected bool Fits(IOperation op, params IrExpr[] parts)
        {
            if (parts.Sum(p => (long)p.Terms) <= MaxTerms)
            {
                return true;
            }

            RefuseSize(op);
            return false;
        }

        protected void RefuseSize(IOperation op)
            => Unsupported(op.Syntax, "an expression with more than " + MaxTerms.ToString(System.Globalization.CultureInfo.InvariantCulture) + " terms when it is written out");

        protected virtual IrExpr? TranslateOne(IOperation op)
        {
            if (op.Type?.TypeKind == TypeKind.Dynamic || op is IDynamicInvocationOperation || op is IDynamicMemberReferenceOperation)
            {
                _report(Diagnostic.Create(SelDiagnostics.Dynamic, op.Syntax.GetLocation(), _rule));
                return null;
            }

            if (TryBigInteger(op, out var big) || TryDecimal(op, out big))
            {
                return big;
            }

            switch (op)
            {
                case IParenthesizedOperation parenthesized:
                    return Translate(parenthesized.Operand);

                case IParameterReferenceOperation parameter:
                    return TranslateParameter(parameter);

                case IConversionOperation conversion:
                    return TranslateConversion(conversion);

                case IConditionalOperation conditional when conditional.WhenFalse != null:
                {
                    var c = Translate(conditional.Condition);
                    var a = Translate(conditional.WhenTrue);
                    var b = Translate(conditional.WhenFalse);
                    if (c is null || a is null || b is null)
                    {
                        return null;
                    }

                    if (a.Type != b.Type)
                    {
                        Unsupported(op.Syntax, "conditional with different branch types");
                        return null;
                    }

                    return IrExpr.Cond(a.Type, c, a, b);
                }

                case IUnaryOperation unary:
                    return TranslateUnary(unary);

                case IBinaryOperation binary:
                    return TranslateBinary(binary);

                case IInvocationOperation math when IsIntegerMath(math.TargetMethod):
                    return IntegerMath(math);

                case IInvocationOperation invocation:
                    _report(Diagnostic.Create(SelDiagnostics.UnknownCall, op.Syntax.GetLocation(), _rule, invocation.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
                    return null;

                case IObjectCreationOperation _:
                case IPropertyReferenceOperation _:
                    if (!op.ConstantValue.HasValue)
                    {
                        _report(Diagnostic.Create(SelDiagnostics.UnknownCall, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                        return null;
                    }

                    break;
            }

            // Literals and compiler constants such as long.MaxValue or named const fields.
            if (op.ConstantValue.HasValue && (op is ILiteralOperation || op is IFieldReferenceOperation || op is ILocalReferenceOperation
                || op is IUnaryOperation || op is IBinaryOperation || op is IDefaultValueOperation))
            {
                var constant = TranslateConstant(op);
                if (constant != null)
                {
                    return constant;
                }
            }

            if (op is ILocalReferenceOperation || op is IFieldReferenceOperation || op is IInstanceReferenceOperation)
            {
                _report(Diagnostic.Create(SelDiagnostics.Capture, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                return null;
            }

            Unsupported(op.Syntax, Describe(op));
            return null;
        }

        /// <summary>
        /// The operations on <c>BigInteger</c> a clause can use (ADR-36): its constants 0 and 1, the conversion of an int or a long, <c>+ - *</c>, the
        /// comparisons, <c>IsZero</c> and <c>IsOne</c>. False for any other operation; the result is null if an operand has been reported.
        /// </summary>
        private bool TryBigInteger(IOperation op, out IrExpr? result)
        {
            result = null;
            switch (op)
            {
                case IDefaultValueOperation _ when ContractBinder.IsBigInteger(op.Type):
                case IPropertyReferenceOperation { Instance: null, Property: { Name: "Zero" } constant } when ContractBinder.IsBigInteger(constant.ContainingType):
                    result = IrExpr.Const(IrType.BigInteger, "0");
                    return true;

                case IPropertyReferenceOperation { Instance: null, Property: { Name: "One" } constant } when ContractBinder.IsBigInteger(constant.ContainingType):
                    result = IrExpr.Const(IrType.BigInteger, "1");
                    return true;

                case IPropertyReferenceOperation { Instance: { } asked, Property: { Name: "IsZero" or "IsOne" } property } when ContractBinder.IsBigInteger(property.ContainingType):
                    result = Translate(asked) is { } value ? IrExpr.Binary(IrOp.Eq, IrType.Bool, false, value, IrExpr.Const(IrType.BigInteger, property.Name == "IsOne" ? "1" : "0")) : null;
                    return true;

                case IConversionOperation { OperatorMethod: { Name: "op_Implicit" } from } conversion when ContractBinder.IsBigInteger(op.Type)
                    && IsOperand(from.Parameters[0].Type, false) && SymbolEqualityComparer.Default.Equals(from.Parameters[0].Type, conversion.Operand.Type):
                    result = Translate(conversion.Operand) is { } number ? Exact(number) : null;
                    return true;

                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus, IsLifted: false, OperatorMethod: { } minus } unary when ContractBinder.IsBigInteger(minus.ContainingType):
                    result = Translate(unary.Operand) is { } operand ? IrExpr.Unary(IrOp.Neg, IrType.BigInteger, false, operand) : null;
                    return true;

                case IBinaryOperation { IsLifted: false, OperatorMethod: { } method } binary when ContractBinder.IsBigInteger(method.ContainingType)
                    && method.Parameters.All(p => IsOperand(p.Type, true)) && BindingDecisions.OperatorOf(binary.OperatorKind, false) is { } what && what is not IrOp.Div and not IrOp.Rem:
                    var (left, right) = (Translate(binary.LeftOperand), Translate(binary.RightOperand));
                    result = left is null || right is null ? null
                        : IrExpr.Binary(what, BindingDecisions.IsComparison(what) ? IrType.Bool : IrType.BigInteger, false, Exact(left), Exact(right));
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// The operations on <c>decimal</c> a clause can use (ADR-48): constants, the conversion of an int or a long, <c>+</c>, <c>-</c> and the comparisons.
        /// False for any other operation; the result is null if an operand has been reported.
        /// </summary>
        private bool TryDecimal(IOperation op, out IrExpr? result)
        {
            result = null;
            if (op.ConstantValue is { HasValue: true, Value: decimal number })
            {
                result = IrExpr.Const(IrType.Decimal, IrDecimal.Units(number).ToString(System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }

            switch (op)
            {
                case IConversionOperation conversion when ContractBinder.IsDecimal(op.Type) && conversion.Operand.Type?.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64:
                    result = Translate(conversion.Operand) is { } whole ? IrExpr.WidenDec(whole) : null;
                    return true;

                case IUnaryOperation { OperatorKind: UnaryOperatorKind.Minus } unary when ContractBinder.IsDecimal(op.Type):
                    result = Translate(unary.Operand) is { } operand ? IrExpr.Unary(IrOp.Neg, IrType.Decimal, false, operand) : null;
                    return true;

                case IBinaryOperation { IsLifted: false } binary when ContractBinder.IsDecimal(binary.LeftOperand.Type) && ContractBinder.IsDecimal(binary.RightOperand.Type)
                    && BindingDecisions.OperatorOf(binary.OperatorKind, false) is { } what:
                    if (what is IrOp.Mul or IrOp.Div or IrOp.Rem)
                    {
                        Unsupported(op.Syntax, "arithmetic on decimal other than + and -");
                        return true;
                    }

                    var (left, right) = (Translate(binary.LeftOperand), Translate(binary.RightOperand));
                    result = left is null || right is null ? null : IrExpr.Binary(what, BindingDecisions.IsComparison(what) ? IrType.Bool : IrType.Decimal, false, left, right);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>The operators of BigInteger exist for more types; the ones for long, for BigInteger and the conversion of an int are read.</summary>
        private static bool IsOperand(ITypeSymbol type, bool inOperator)
            => type.SpecialType == SpecialType.System_Int64 || (inOperator ? ContractBinder.IsBigInteger(type) : type.SpecialType == SpecialType.System_Int32);

        /// <summary>The number without a width.</summary>
        private static IrExpr Exact(IrExpr value)
            => value.Type == IrType.BigInteger ? value : value.Kind == IrKind.Const ? IrExpr.Const(IrType.BigInteger, value.Value!) : IrExpr.WidenBig(value);

        private static IrExpr? TranslateConstant(IOperation op)
        {
            var type = ContractBinder.MapType(op.Type);
            var value = op.ConstantValue.Value;
            return type is null || value is null ? null
                : value is bool b ? IrExpr.Bool(b)
                : IrExpr.Const(type.Value, System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!);
        }

        private IrExpr? TranslateParameter(IParameterReferenceOperation parameter)
        {
            if (_parameters.TryGetValue(parameter.Parameter, out var known))
            {
                return known;
            }

            _report(Diagnostic.Create(SelDiagnostics.Capture, parameter.Syntax.GetLocation(), _rule, parameter.Parameter.Name));
            return null;
        }

        private IrExpr? TranslateConversion(IConversionOperation conversion)
        {
            var from = conversion.Operand.Type;
            var to = conversion.Type;
            var common = conversion.Conversion;
            if (common.IsUserDefined || conversion.OperatorMethod != null)
            {
                _report(Diagnostic.Create(SelDiagnostics.UnsupportedConversion, conversion.Syntax.GetLocation(), _rule, "user-defined", Show(from), Show(to)));
                return null;
            }

            // A constant operand is taken with its target type, for example 0 as long.
            if (conversion.ConstantValue.HasValue)
            {
                var constant = TranslateConstant(conversion);
                if (constant != null)
                {
                    return constant;
                }
            }

            var source = ContractBinder.MapType(from);
            var target = ContractBinder.MapType(to);
            // Between an enum and its underlying type, and from a narrow integer to int, the value stays the same.
            var keeps = ContractBinder.MapNumber(from) is { } narrow && ContractBinder.MapNumber(to) is { } wide
                ? IrTyping.Keeps(narrow, wide) && (common.IsNumeric || ContractBinder.IsEnumConversion(from, to))
                : (bool?)null;
            if (source != null && (common.IsIdentity || (source == target && keeps == true)))
            {
                return Translate(conversion.Operand);
            }

            if (keeps == true && (target == IrType.Int64 || (source == IrType.UInt32 && target == IrType.UInt64)))
            {
                var operand = Translate(conversion.Operand);
                return operand is null ? null : target == IrType.Int64 ? IrExpr.Widen(operand) : IrExpr.WidenUn(operand);
            }

            RefuseConversion(conversion, keeps == false ? "narrowing" : common.IsImplicit ? "implicit" : "explicit");
            return null;
        }

        protected void RefuseConversion(IConversionOperation conversion, string kind)
            => _report(Diagnostic.Create(SelDiagnostics.UnsupportedConversion, conversion.Syntax.GetLocation(), _rule, kind, Show(conversion.Operand.Type), Show(conversion.Type)));

        private IrExpr? TranslateUnary(IUnaryOperation unary)
        {
            if (unary.OperatorMethod != null)
            {
                _report(Diagnostic.Create(SelDiagnostics.OverloadedOperator, unary.Syntax.GetLocation(), _rule, unary.OperatorMethod.Name, ""));
                return null;
            }

            if (unary.ConstantValue.HasValue)
            {
                var constant = TranslateConstant(unary);
                if (constant != null)
                {
                    return constant;
                }
            }

            var operand = Translate(unary.Operand);
            if (operand is null)
            {
                return null;
            }

            if (unary.OperatorKind == UnaryOperatorKind.Not && operand.Type == IrType.Bool)
            {
                return IrExpr.Unary(IrOp.Not, IrType.Bool, false, operand);
            }

            // ~a is a with every bit turned over.
            if (unary.OperatorKind == UnaryOperatorKind.BitwiseNegation && ContractBinder.MapNumber(unary.Type) is { } number)
            {
                return IrExpr.Binary(IrOp.BitXor, operand.Type, false, operand, IrExpr.Const(operand.Type, number.IsSigned() ? "-1" : number.Max().ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }

            if (unary.OperatorKind == UnaryOperatorKind.Minus && operand.Type != IrType.Bool && ContractBinder.MapType(unary.Type) == operand.Type)
            {
                return IrExpr.Unary(IrOp.Neg, operand.Type, unary.IsChecked, operand);
            }

            Unsupported(unary.Syntax, Describe(unary));
            return null;
        }

        private IrExpr? TranslateBinary(IBinaryOperation binary)
        {
            if (binary.OperatorMethod != null)
            {
                _report(Diagnostic.Create(SelDiagnostics.OverloadedOperator, binary.Syntax.GetLocation(), _rule, binary.OperatorMethod.Name, ""));
                return null;
            }

            if (binary.ConstantValue.HasValue)
            {
                var constant = TranslateConstant(binary);
                if (constant != null)
                {
                    return constant;
                }
            }

            if (OperatorOf(binary, binary.Type) is not { } op)
            {
                // Also & and | of truth values without short-circuit: deliberately not allowed, so that the evaluation order stays unambiguous.
                Unsupported(binary.Syntax, Describe(binary));
                return null;
            }

            var left = Translate(binary.LeftOperand);
            var right = Translate(binary.RightOperand);
            return left is null || right is null ? null : Combine(binary, op, left, right);
        }

        protected static IrOp? OperatorOf(IBinaryOperation binary, ITypeSymbol? type) => BindingDecisions.OperatorOf(binary.OperatorKind, ContractBinder.MapNumber(type) != null);

        /// <summary>The operation on two translated operands. For a lifted one they are the values, and its type counts without the <c>Nullable</c>.</summary>
        protected IrExpr? Combine(IBinaryOperation binary, IrOp op, IrExpr left, IrExpr right)
        {
            var type = ContractBinder.OptionalValue(binary.Type) ?? binary.Type;
            if (left.Type != right.Type)
            {
                Unsupported(binary.Syntax, "operands of different types without explicit widening");
                return null;
            }

            switch (op)
            {
                case IrOp.Add:
                case IrOp.Sub:
                case IrOp.Mul:
                    if (ContractBinder.MapNumber(type) is not { } sum || !BindingDecisions.ComputesIn(sum, left.Type))
                    {
                        Unsupported(binary.Syntax, "arithmetic outside int, uint, long and ulong");
                        return null;
                    }

                    return IrExpr.Binary(op, left.Type, binary.IsChecked, left, right);
                case IrOp.Div:
                case IrOp.Rem:
                case IrOp.BitAnd:
                case IrOp.BitOr:
                case IrOp.BitXor:
                    return IrExpr.Binary(op, left.Type, false, left, right);
                case IrOp.And:
                case IrOp.Or:
                    if (left.Type != IrType.Bool)
                    {
                        Unsupported(binary.Syntax, "logic outside bool");
                        return null;
                    }

                    return IrExpr.Binary(op, IrType.Bool, false, left, right);
                case IrOp.Eq:
                case IrOp.Ne:
                    return IrExpr.Binary(op, IrType.Bool, false, left, right);
                default:
                    if (left.Type == IrType.Bool)
                    {
                        Unsupported(binary.Syntax, "ordering comparison on bool");
                        return null;
                    }

                    return IrExpr.Binary(op, IrType.Bool, false, left, right);
            }
        }

        protected void Unsupported(SyntaxNode syntax, string what)
            => _report(Diagnostic.Create(SelDiagnostics.UnsupportedConstruct, syntax.GetLocation(), _rule, what));

        private static string Show(ITypeSymbol? type) => type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "?";

        protected static string Describe(IOperation op)
        {
            var text = op.Syntax.ToString();
            return text.Length > 60 ? text.Substring(0, 57) + "..." : text;
        }
    }
}
