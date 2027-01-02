namespace Selvage.Frontend.Binding
{
    /// <summary>A domain case from <c>[Example]</c>.</summary>
    public sealed class DeclaredExample
    {
        public DeclaredExample(IReadOnlyList<string> arguments, string? returns, string? note)
        {
            Arguments = arguments; Returns = returns; Note = note;
        }

        public IReadOnlyList<string> Arguments { get; }
        public string? Returns { get; }
        public string? Note { get; }
    }

    /// <summary>A rule as declared on a method via attribute.</summary>
    public sealed class DeclaredRule
    {
        public DeclaredRule(string id, IMethodSymbol method, Location location, string? title, string? owner, string? proof,
            string? statement, string? level, int version, IReadOnlyList<DeclaredExample> examples)
        {
            Id = id; Method = method; Location = location; Title = title; Owner = owner; Proof = proof;
            Statement = statement; Level = level; Version = version; Examples = examples;
        }

        public string Id { get; }
        public IMethodSymbol Method { get; }

        /// <summary>The method name in the source text. Check results appear there.</summary>
        public Location Location { get; }
        public string? Title { get; }
        public string? Owner { get; }
        public string? Proof { get; }
        public string? Statement { get; }
        public string? Level { get; }
        public int Version { get; }
        public IReadOnlyList<DeclaredExample> Examples { get; }

        /// <summary>The rule of the class that the proof of this rule starts from, or that this method has to keep.</summary>
        public ClassRule? Class { get; set; }

        /// <summary>What the source text says about the loops of the method, in their order.</summary>
        public IReadOnlyList<IrLoop> Loops { get; set; } = [];

        /// <summary>True for contract rules from <c>[Requires]</c> and <c>[Ensures]</c>.</summary>
        public bool IsContract
        {
            [Verify]
            get
            {
                Spec.Ensures((bool r) => r == (Statement == null));

                return Statement is null;
            }
        }
    }

    /// <summary>
    /// The finite workflow of a rule with <c>[Transition]</c> and <c>Spec.State</c>, together with its conditions in the bound rule.
    /// </summary>
    internal sealed class Workflow
    {
        public int Initial;
        public int States;
        public int Actions;
        public Location State = Location.None;
        public Location Step = Location.None;

        /// <summary>The condition of <c>Spec.State</c>, over the parameters of the method.</summary>
        public IrExpr? Valid;

        /// <summary>The successor that <c>Spec.Step</c> states, over the same.</summary>
        public IrExpr? Next;

        /// <summary>That state and action, the two parameters, are numbers of one.</summary>
        public IrExpr Bounds()
        {
            static IrExpr Within(int parameter, int count, IrExpr? before)
            {
                IrExpr Compare(IrOp op, IrExpr left, IrExpr right) => IrExpr.Binary(op, IrType.Bool, false, left, right);
                IrExpr Number(int value) => IrExpr.Const(IrType.Int32, value.ToString(CultureInfo.InvariantCulture));
                var value = IrExpr.Param(parameter, IrType.Int32);
                var positive = Compare(IrOp.Le, Number(0), value);
                return Compare(IrOp.And, before is null ? positive : Compare(IrOp.And, before, positive), Compare(IrOp.Lt, value, Number(count)));
            }

            return Within(1, Actions, Within(0, States, null));
        }

        /// <summary>
        /// Reports an initial state and a step that <c>Spec.State</c> leaves out. The rule covers every state that satisfies the condition,
        /// so it stays true without them, but it is silent about a state the workflow is in. A successor counts as a state if the
        /// value itself lies below the number of states; what a larger value encodes is not known here.
        /// </summary>
        public void Check(IrRule rule, string method, Action<Diagnostic> report)
        {
            IrValue[] At(int state, int action) => new[] { IrValue.Of(state), IrValue.Of(action) };
            bool IsValid(int state) => IrEvaluator.Evaluate(Valid!, At(state, 0), null).IsTrue;

            if (!IsValid(Initial))
            {
                report(Diagnostic.Create(SelDiagnostics.InvalidInitialState, State, method, Initial));
            }

            for (var state = 0; state < States; state++)
            {
                for (var action = 0; action < Actions; action++)
                {
                    if (!IrEvaluator.Evaluate(rule.Requires!, At(state, action), null).IsTrue)
                    {
                        continue;
                    }

                    var next = IrEvaluator.Evaluate(Next!, At(state, action), null);
                    if (!next.IsOverflow && next.Number >= 0 && next.Number < States && !IsValid((int)next.Number))
                    {
                        report(Diagnostic.Create(SelDiagnostics.StepLeavesStates, Step, method, state, action, (int)next.Number));
                        return;
                    }
                }
            }
        }
    }

    /// <summary>The rules of a compilation that stand at a method.</summary>
    public sealed class AttributeRules
    {
        internal AttributeRules(ImmutableArray<DeclaredRule> declared, IReadOnlyList<BoundRule> bound)
        {
            Declared = declared; Bound = bound;
        }

        /// <summary>Every one that is written completely.</summary>
        public ImmutableArray<DeclaredRule> Declared { get; }

        /// <summary>Those of them whose clauses lie in the language.</summary>
        public IReadOnlyList<BoundRule> Bound { get; }
    }

    /// <summary>
    /// Reads <c>[Verify]</c> with the Spec calls in the method body. Each clause is translated once, where the user wrote it: only there do its names,
    /// constants and <c>#if</c> mean what the user meant (issue 145).
    /// Attributes are recognized by the symbol from Selvage.Contracts, never by name alone.
    /// </summary>
    public static class AttributeContracts
    {
        /// <summary>The most parameters a method with a rule can have: as many as <c>Func</c> and <c>Action</c> of .NET.</summary>
        public const int MaxParameters = 16;

        private const string Contracts = "Selvage.Contracts";

        public static AttributeRules Read(Compilation compilation, System.Action<Diagnostic> report, CancellationToken cancellationToken = default)
            => Read(compilation, report, floatingPoint: false, cancellationToken);

        /// <summary>Opt into floating-point clauses for program proofs (issue 351).</summary>
        internal static AttributeRules Read(Compilation compilation, System.Action<Diagnostic> report, bool floatingPoint, CancellationToken cancellationToken = default)
        {
            var declared = ImmutableArray.CreateBuilder<DeclaredRule>();
            var bound = new List<BoundRule>();
            // All types of this name: the singular form answers null as soon as a second assembly has one, whether it is accessible or not.
            if (!compilation.GetTypesByMetadataName("Selvage.VerifyAttribute").Any(t => t.ContainingAssembly?.Name == Contracts))
            {
                return new AttributeRules(declared.ToImmutable(), bound);
            }

            var classes = ClassRule.Read(compilation, report, cancellationToken);
            var read = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            var attributes = new HashSet<(SyntaxTree, TextSpan)>();
            void Read(IMethodSymbol method, Location location, ClassRule? ofClass)
            {
                read.Add(method.PartialDefinitionPart ?? method);
                attributes.UnionWith(method.GetAttributes().Where(a => IsVerify(a.AttributeClass)).Select(a => (a.ApplicationSyntaxReference!.SyntaxTree, a.ApplicationSyntaxReference.Span)));

                var (rules, refused) = (bound.Count, false);
                void Report(Diagnostic diagnostic)
                {
                    refused |= diagnostic.DefaultSeverity == DiagnosticSeverity.Error;
                    report(diagnostic);
                }

                ReadVerify(compilation, method, location, ofClass, declared, bound, Report, floatingPoint);
                if (bound.Count == rules && !refused)
                {
                    // A declared rule that is not bound is left out later, because its diagnostic is expected to be there already (issue 470).
                    throw new System.InvalidOperationException("The rule of " + method.ToDisplayString() + " was neither bound nor refused.");
                }
            }

            foreach (var tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                SemanticModel? model = null;
                Orphans(compilation, tree, report, cancellationToken);
                foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes())
                {
                    if (Marked(node) is not { } name)
                    {
                        continue;
                    }

                    model ??= compilation.GetSemanticModel(tree);
                    if (MethodAt(model, node, cancellationToken) is { } method && IsVerified(method))
                    {
                        Read(method, name.GetLocation(), classes.FirstOrDefault(c => SymbolEqualityComparer.Default.Equals(c.Type, method.ContainingType)));
                    }
                }

                // Wherever else the compiler lets the attribute stand, or ignores it with no more than a warning, nobody would look at it.
                foreach (var attribute in tree.GetRoot(cancellationToken).DescendantNodes().OfType<AttributeSyntax>().Where(a => !attributes.Contains((tree, a.Span))))
                {
                    model ??= compilation.GetSemanticModel(tree);
                    if (model.GetSymbolInfo(attribute, cancellationToken).Symbol is IMethodSymbol constructor && IsVerify(constructor.ContainingType))
                    {
                        report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, attribute.GetLocation(), attribute.Name, "[Verify] belongs to a method, an accessor or a constructor, and here it marks none"));
                    }
                }
            }

            // Whoever writes a field of such a rule has to keep it, also without [Verify].
            foreach (var one in classes)
            {
                foreach (var keeper in one.Keepers.Where(k => !read.Contains(k.PartialDefinitionPart ?? k)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // The name of the method or, for a constructor nobody wrote, of the class.
                    var at = keeper.Locations.Concat(one.Type.Locations).First(l => l.IsInSource);
                    Read(keeper, at, one);
                }
            }

            return new AttributeRules(declared.ToImmutable(), bound);
        }

        /// <summary>The name, or what stands in its place, of everything with attributes that the compiler lets carry one for methods.</summary>
        private static SyntaxToken? Marked(SyntaxNode node) => node switch
        {
            MethodDeclarationSyntax { AttributeLists.Count: > 0 } method => method.Identifier,
            ConstructorDeclarationSyntax { AttributeLists.Count: > 0 } constructor => constructor.Identifier,
            AccessorDeclarationSyntax { AttributeLists.Count: > 0 } accessor => accessor.Keyword,
            OperatorDeclarationSyntax { AttributeLists.Count: > 0 } binary => binary.OperatorToken,
            ConversionOperatorDeclarationSyntax { AttributeLists.Count: > 0 } conversion => conversion.OperatorKeyword,
            DestructorDeclarationSyntax { AttributeLists.Count: > 0 } destructor => destructor.Identifier,
            LocalFunctionStatementSyntax { AttributeLists.Count: > 0 } local => local.Identifier,
            LambdaExpressionSyntax { AttributeLists.Count: > 0 } lambda => lambda.ArrowToken,
            TypeDeclarationSyntax { AttributeLists.Count: > 0, ParameterList: not null } type => type.Identifier,
            _ => null,
        };

        /// <summary>The method that one of the <see cref="Marked"/> nodes declares; a class with parameters declares its primary constructor.</summary>
        private static IMethodSymbol? MethodAt(SemanticModel model, SyntaxNode node, CancellationToken cancellationToken) => node switch
        {
            LambdaExpressionSyntax => model.GetSymbolInfo(node, cancellationToken).Symbol as IMethodSymbol,
            TypeDeclarationSyntax type => model.GetDeclaredSymbol(type, cancellationToken)?.InstanceConstructors.FirstOrDefault(c => c.DeclaringSyntaxReferences.Any(r => r.SyntaxTree == type.SyntaxTree && r.Span == type.Span)),
            _ => model.GetDeclaredSymbol(node, cancellationToken) as IMethodSymbol,
        };

        /// <summary>What the light bulb of the editor may offer for this diagnostic (Selvage.CodeFixes); null for nothing.</summary>
        private static ImmutableDictionary<string, string?>? Fix(bool applies, string kind) => applies ? ImmutableDictionary<string, string?>.Empty.Add("fix", kind) : null;

        /// <summary>Whether a rule can speak about this kind of method: an ordinary one, an accessor of a property or an indexer, or the constructor of an object.</summary>
        internal static bool CanCarryARule(IMethodSymbol method) => BindingDecisions.CanCarryARule(method.MethodKind) || method.MethodKind == MethodKind.Constructor;

        /// <summary>Whether the method carries the <c>[Verify]</c> of Selvage.</summary>
        public static bool IsVerified(IMethodSymbol method) => method.GetAttributes().Any(a => IsVerify(a.AttributeClass));

        private static bool IsVerify(INamedTypeSymbol? type)
            => type?.Name == "VerifyAttribute" && type.ContainingNamespace?.ToDisplayString() == "Selvage" && type.ContainingAssembly?.Name == Contracts;

        /// <summary>
        /// Clauses in a member without <c>[Verify]</c>. The compiler removes the calls, so without a
        /// diagnostic the rule would disappear without a trace.
        /// </summary>
        private static void Orphans(Compilation compilation, SyntaxTree tree, System.Action<Diagnostic> report, CancellationToken cancellationToken)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var call in SpecCalls(model, tree.GetRoot(cancellationToken)))
            {
                var member = call.Ancestors().First(a => a is MemberDeclarationSyntax || a is AccessorDeclarationSyntax);
                var symbol = model.GetDeclaredSymbol(member, cancellationToken);
                if (!(symbol is IMethodSymbol method && IsVerified(method)))
                {
                    // The attribute alone corrects a clause that already stands at the start of a method that can have a rule.
                    var attribute = symbol is IMethodSymbol { IsGenericMethod: false, ContainingType: { IsGenericType: false } } unmarked && CanCarryARule(unmarked) && ContractBlock(model, member).Contains(call);
                    report(Diagnostic.Create(SelDiagnostics.OrphanedClause, call.GetLocation(), Fix(attribute, "verify"), CalledName(model, call),
                        symbol?.Name ?? "this place"));
                }
            }

            // Calls to contract markers outside a clause would survive compilation.
            var root = tree.GetRoot(cancellationToken);
            var clauses = new Lazy<List<TextSpan>>(() => SpecCalls(model, root).Select(c => c.Span).ToList());
            foreach (var call in Calls(model, root, name => name == "Old" || name == "SameValues" || name == "SameValuesInAnyOrder").Where(c => !clauses.Value.Any(s => s.Contains(c.Span))))
            {
                report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), model.GetEnclosingSymbol(call.SpanStart, cancellationToken)?.Name ?? "?",
                    CalledName(model, call) != "Old"
                        ? "Spec." + CalledName(model, call) + " belongs in Spec.Requires or Spec.Ensures"
                        : "Spec.Old belongs in Spec.Ensures; here it is an ordinary call that returns the present value"));
            }
        }

        /// <summary>The name written at the call; <c>null</c> where none can be read, for example in <c>((Spec.Ensures))(...)</c>.</summary>
        private static string? WrittenName(InvocationExpressionSyntax call)
            => call.Expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.ValueText : (call.Expression as SimpleNameSyntax)?.Identifier.ValueText;

        /// <summary>The name of the method behind one of the <see cref="Calls"/>, however the call is written.</summary>
        internal static string CalledName(SemanticModel model, InvocationExpressionSyntax call) => Called(model, call)!.Name;

        /// <summary>The called method. An argument that does not compile leaves only a candidate; the call is a clause nevertheless.</summary>
        private static IMethodSymbol? Called(SemanticModel model, InvocationExpressionSyntax call)
        {
            var info = model.GetSymbolInfo(call);
            return (info.Symbol ?? info.CandidateSymbols.FirstOrDefault()) as IMethodSymbol;
        }

        /// <summary>Whether the method is one of <c>Selvage.Spec</c>, and not of another class of that name.</summary>
        internal static bool IsSpec(IMethodSymbol method)
            => method.ContainingType?.Name == "Spec" && method.ContainingNamespace?.ToDisplayString() == "Selvage" && method.ContainingAssembly?.Name == Contracts;

        [Verify]
        private static bool IsClauseName(string name)
        {
            Spec.Ensures((bool r) => r == (name == "Requires" || name == "Ensures" || name == "Throws" || name == "State" || name == "Step" || name == "Invariant" || name == "Decreases"));

            return name == "Requires" || name == "Ensures" || name == "Throws" || name == "State" || name == "Step" || LoopTranslator.IsLoopClause(name);
        }

        /// <summary>
        /// The statements of the contract block: the Spec calls at the start of the body. Constants and
        /// local functions may stand between them, because neither of them executes anything.
        /// </summary>
        private static HashSet<SyntaxNode> ContractBlock(SemanticModel model, SyntaxNode method)
        {
            var block = new HashSet<SyntaxNode>();
            var body = method is AccessorDeclarationSyntax accessor ? accessor.Body : (method as BaseMethodDeclarationSyntax)?.Body;
            foreach (var statement in body?.Statements ?? default)
            {
                if (statement is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } && SpecCalls(model, statement).Contains(call))
                {
                    block.Add(call);
                }
                else if (!(statement is LocalDeclarationStatementSyntax { IsConst: true } || statement is LocalFunctionStatementSyntax || statement is EmptyStatementSyntax))
                {
                    break;
                }
            }

            return block;
        }

        /// <summary>The calls to <c>Selvage.Spec</c> in the body of a method, in source order.</summary>
        public static IEnumerable<InvocationExpressionSyntax> SpecCalls(SemanticModel model, SyntaxNode method) => Calls(model, method, IsClauseName);

        /// <summary>The calls of <c>Spec.Always</c>, which belong to a class and not to the method around them.</summary>
        internal static IEnumerable<InvocationExpressionSyntax> AlwaysCalls(SemanticModel model, SyntaxNode node) => Calls(model, node, name => name == "Always");

        /// <summary>Those of them that are the contract. The clauses at loops only help the proof.</summary>
        public static IEnumerable<InvocationExpressionSyntax> ContractCalls(SemanticModel model, SyntaxNode method) => SpecCalls(model, method).Where(c => !LoopTranslator.IsLoopClause(CalledName(model, c)));

        private static IEnumerable<InvocationExpressionSyntax> Calls(SemanticModel model, SyntaxNode method, Func<string, bool> named)
        {
            foreach (var call in method.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
            {
                // The name is only a cheap filter before the semantic model is asked; the symbol decides. A call without a
                // readable name is asked about as well: the compiler leaves out a clause however it is written, so one that
                // is not seen here would be gone from the rule and from the DLL without a word.
                if ((!(WrittenName(call) is { } written) || named(written)) && Called(model, call) is { } target && IsSpec(target) && named(target.Name))
                {
                    yield return call;
                }
            }
        }

        /// <summary>
        /// The internal identifier of a method marked with [Verify]: up to eight characters of the name
        /// for the reader, then 32 bits of the hash over the whole method identity. The documentation
        /// comment ID names namespace, type, method and parameters, so that methods of the same name
        /// in different types and overloads differ. Stable across builds.
        /// </summary>
        public static string VerifyId(IMethodSymbol method)
        {
            var name = new string(method.Name.ToUpperInvariant().Where(c => (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')).ToArray());
            if (name.Length == 0 || name[0] < 'A')
            {
                name = "V" + name;
            }

            name = name.Substring(0, System.Math.Min(name.Length, 8));
            var identity = method.GetDocumentationCommentId() ?? method.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat);
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(identity));
                return name + string.Concat(hash.Take(4).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
            }
        }

        private static void ReadVerify(Compilation compilation, IMethodSymbol method, Location location, ClassRule? ofClass, ImmutableArray<DeclaredRule>.Builder declared,
            List<BoundRule> bound, System.Action<Diagnostic> report, bool floatingPoint)
        {
            var id = VerifyId(method);
            var problem = SignatureProfile.Declaration(method);

            // A constructor nobody wrote has no text; the class stands for it.
            var syntax = (method.IsImplicitlyDeclared ? method.ContainingType : (ISymbol)method).DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (problem != null || syntax is null)
            {
                report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, location, method.Name, problem ?? "the source text of the method is missing"));
                return;
            }

            var keeps = ofClass?.IsKeptBy(method) == true;
            if (syntax is TypeDeclarationSyntax && !keeps)
            {
                report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, location, method.Name, "a primary constructor has no body in which a clause could stand"));
                return;
            }

            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            var transition = method.GetAttributes().FirstOrDefault(a => a.AttributeClass is INamedTypeSymbol t && t.Name == "TransitionAttribute"
                && t.ContainingNamespace?.ToDisplayString() == "Selvage" && t.ContainingAssembly?.Name == Contracts);
            Location? stateLocation = null;
            ExpressionSyntax? stepClause = null;
            int states = 0, actions = 0, initial = 0;
            if (transition != null)
            {
                int Number(string key) => transition.NamedArguments.Where(a => a.Key == key).Select(a => a.Value.Value as int? ?? 0).FirstOrDefault();
                (states, actions, initial) = (Number("StateCount"), Number("ActionCount"), Number("InitialState"));
                if (!method.IsStatic || method.Parameters.Length != 2 || method.Parameters.Any(p => p.Type.SpecialType != SpecialType.System_Int32)
                    || method.ReturnType.SpecialType != SpecialType.System_Int32 || !IrTyping.IsWorkflow(states, actions, initial))
                {
                    report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, location, method.Name,
                        "[Transition] expects int Method(int state, int action), 1 to 64 states and actions and an initial state within the bounds"));
                    return;
                }
            }

            var ensures = false;
            Location? ensuresLocation = null;
            string? resultName = null;
            var throws = false;
            // A primary constructor, and one that nobody wrote, is declared by the class and has no body.
            var written = syntax is TypeDeclarationSyntax ? new List<InvocationExpressionSyntax>() : SpecCalls(model, syntax).ToList();
            var calls = written.Where(c => !LoopTranslator.IsLoopClause(CalledName(model, c))).ToList();
            var contractBlock = ContractBlock(model, syntax);
            var misplaced = calls.Where(c => !contractBlock.Contains(c)).ToList();
            foreach (var call in misplaced)
            {
                report(Diagnostic.Create(SelDiagnostics.MisplacedClause, call.GetLocation(), Fix(CalledName(model, call) is "Requires" or "Ensures", "start"), method.Name, CalledName(model, call), "the method body; here it would silently hold for every call"));
            }

            if (misplaced.Count > 0)
            {
                return;
            }

            // A clause that does not compile has no meaning. The compiler's own error blocks the rule, at its own position.
            var invalid = written.SelectMany(c => model.GetDiagnostics(c.Span)).Where(d => d.DefaultSeverity == DiagnosticSeverity.Error).ToList();
            if (invalid.Count > 0)
            {
                invalid.ForEach(report);
                return;
            }

            if (keeps && calls.FirstOrDefault(c => CalledName(model, c) == "Requires") is { } required)
            {
                report(Diagnostic.Create(SelDiagnostics.ClassRule, required.GetLocation(), method.ContainingType.Name,
                    "'" + method.Name + "' has to keep it for every call, and nothing checks a Spec.Requires at the caller; refuse the input with an exception and Spec.Throws"));
                return;
            }

            foreach (var call in calls)
            {
                var name = CalledName(model, call);
                var argument = call.ArgumentList.Arguments[0].Expression;

                if (name == "State" || name == "Step")
                {
                    if (transition is null || (name == "State" ? stateLocation != null : stepClause != null))
                    {
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), method.Name, transition is null
                            ? "Spec." + name + " belongs to a method with [Transition]"
                            : "Spec." + name + " appears at most once per method"));
                        return;
                    }

                    if (name == "Step")
                    {
                        stepClause = argument;
                        continue;
                    }

                    var one = argument is ParenthesizedLambdaExpressionSyntax p1 && p1.ParameterList.Parameters.Count == 1
                        ? p1.ParameterList.Parameters[0].Identifier.ValueText
                        : (argument as SimpleLambdaExpressionSyntax)?.Parameter.Identifier.ValueText;
                    if (one is null || !(((LambdaExpressionSyntax)argument).Body is ExpressionSyntax))
                    {
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), method.Name, "Spec.State expects a lambda of the form (int s) => condition"));
                        return;
                    }

                    stateLocation = argument.GetLocation();
                }
                else if (name == "Throws")
                {
                    if (transition != null)
                    {
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), method.Name, "a method with [Transition] returns for every valid pair of state and action; Spec.Throws does not belong to it"));
                        return;
                    }

                    var exception = ((IMethodSymbol)model.GetSymbolInfo(call).Symbol!).TypeArguments[0];
                    if (!IrExceptions.Known.Contains(exception.ToDisplayString()) || !ContractBinder.IsPlatform(exception.ContainingAssembly, method))
                    {
                        var at = call.DescendantNodes().OfType<GenericNameSyntax>().First().TypeArgumentList.Arguments[0];
                        report(Diagnostic.Create(SelDiagnostics.UnknownException, at.GetLocation(), method.Name, exception.ToDisplayString()));
                        return;
                    }

                    throws = true;
                }
                else if (name == "Ensures" && method.ReturnsVoid)
                {
                    if (!(argument is ParenthesizedLambdaExpressionSyntax { ParameterList: { Parameters: { Count: 0 } }, Body: ExpressionSyntax _ }))
                    {
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), method.Name,
                            "the method returns nothing; Spec.Ensures expects a lambda of the form () => condition"));
                        return;
                    }

                    ensures = true;
                }
                else if (name == "Ensures")
                {
                    string? parameter = argument is ParenthesizedLambdaExpressionSyntax wide && wide.ParameterList.Parameters.Count == 1
                        ? wide.ParameterList.Parameters[0].Identifier.ValueText
                        : (argument as SimpleLambdaExpressionSyntax)?.Parameter.Identifier.ValueText;
                    if (parameter is null || !(((LambdaExpressionSyntax)argument).Body is ExpressionSyntax)
                        || (resultName != null && resultName != parameter))
                    {
                        var otherName = parameter != null && resultName != null && resultName != parameter;
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), Fix(otherName, "result-name"), method.Name, otherName
                            ? "all Spec.Ensures of a method name the return value the same ('" + resultName + "')"
                            : "Spec.Ensures expects a lambda of the form (long result) => condition"));
                        return;
                    }

                    // The clause is bound against the return type of the method; another type written in the
                    // lambda would be replaced without a word.
                    var stated = ((IMethodSymbol)model.GetSymbolInfo(call).Symbol!).TypeArguments[0];
                    if (!SymbolEqualityComparer.Default.Equals(stated, method.ReturnType))
                    {
                        var at = argument is ParenthesizedLambdaExpressionSyntax typed ? typed.ParameterList.Parameters[0].GetLocation() : argument.GetLocation();
                        // Spec.Ensures<long>(...) states the type twice.
                        var typedOnce = argument is ParenthesizedLambdaExpressionSyntax && !call.Expression.DescendantNodesAndSelf().OfType<GenericNameSyntax>().Any();
                        report(Diagnostic.Create(SelDiagnostics.UnsupportedConversion, at, Fix(typedOnce, "result-type"), method.Name, "return value",
                            method.ReturnType.ToDisplayString(), stated.ToDisplayString()));
                        return;
                    }

                    ensures = true;
                    ensuresLocation ??= argument.GetLocation();
                    resultName = parameter;
                }
            }

            if (transition != null && stepClause is null)
            {
                report(Diagnostic.Create(SelDiagnostics.IncompleteRule, location, method.Name, "Spec.Step with the expected successor value is missing for [Transition]"));
                return;
            }

            resultName ??= stepClause != null ? "result" : null;
            if (!ensures && stepClause is null && !throws && !keeps)
            {
                report(Diagnostic.Create(SelDiagnostics.IncompleteRule, location, method.Name, "the postcondition (Spec.Ensures) is missing"));
                return;
            }

            if (method.Parameters.Any(p => p.Name == resultName))
            {
                report(Diagnostic.Create(SelDiagnostics.IncompleteRule, ensuresLocation ?? location, method.Name,
                    "the lambda parameter of Spec.Ensures has the same name as a parameter of the method"));
                return;
            }

            if (ContractBinder.BindTarget(method, method.Name, location, true, report, floatingPoint) is not { } target
                || LoopTranslator.Read(model, syntax, target, method, written.Except(calls).ToList(), report) is not { } loops)
            {
                return;
            }

            declared.Add(new DeclaredRule(id, method, location, method.MethodKind == MethodKind.Constructor ? method.ContainingType.Name + " (constructor)" : method.Name, null, null, null, null, 1, new List<DeclaredExample>())
            {
                Loops = loops,
                Class = keeps || ofClass?.HoldsAtStartOf(method) == true ? ofClass : null,
            });

            var workflow = transition is null ? null : new Workflow
            {
                Initial = initial, States = states, Actions = actions, State = stateLocation ?? location, Step = stepClause!.GetLocation(),
            };
            if (ContractBinder.BindMethod(method, target, id, location, calls.Select(c => model.GetOperation(c)), workflow, report, floatingPoint, ofClass) is not { } rule)
            {
                return;
            }

            bound.Add(rule);
            if (workflow?.Valid != null)
            {
                workflow.Check(rule.Rule, method.Name, report);
            }
        }
    }
}
