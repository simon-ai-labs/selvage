using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Selvage.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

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

        /// <summary>True for contract rules from <c>[Requires]</c> and <c>[Ensures]</c>.</summary>
        public bool IsContract => Statement is null;
    }

    /// <summary>
    /// Result of the lowering: a compilation with an additional, generated source text in which
    /// every contract rule is written as <c>Verify.For(...).Rule(...).Requires(...).Ensures(...)</c>.
    /// The binder then processes both notations with the same translation.
    /// </summary>
    public sealed class Lowering
    {
        private readonly SyntaxTree? _tree;
        private readonly List<Segment> _segments;

        internal Lowering(Compilation compilation, SyntaxTree? tree, List<Segment> segments, ImmutableArray<DeclaredRule> declared)
        {
            Compilation = compilation; _tree = tree; _segments = segments; Declared = declared;
        }

        public Compilation Compilation { get; }
        public ImmutableArray<DeclaredRule> Declared { get; }

        /// <summary>The generated source text, if there are contract rules on methods.</summary>
        public SyntaxTree? Tree => _tree;

        /// <summary>Rule to which a position in the generated source text belongs.</summary>
        public string? RuleAt(Location location)
            => location.SourceTree == _tree && _tree != null ? Find(location.SourceSpan.Start)?.Rule : null;

        /// <summary>Maps a position in the generated source text to the attribute or the method.</summary>
        public Location Map(Location location)
        {
            if (_tree is null || location.SourceTree != _tree)
            {
                return location;
            }

            var segment = Find(location.SourceSpan.Start);
            if (segment is null)
            {
                return Location.None;
            }

            if (segment.PreciseStart < 0 || segment.Origin.SourceTree is null)
            {
                return segment.Origin;
            }

            int offset = location.SourceSpan.Start - segment.Start;
            int length = System.Math.Max(1, System.Math.Min(location.SourceSpan.Length, segment.Length - offset));
            return Location.Create(segment.Origin.SourceTree, new TextSpan(segment.PreciseStart + offset, length));
        }

        /// <summary>The same diagnostic at the mapped location.</summary>
        public Diagnostic Map(Diagnostic diagnostic)
        {
            if (_tree is null || diagnostic.Location.SourceTree != _tree)
            {
                return diagnostic;
            }

            return Diagnostic.Create(diagnostic.Descriptor.Id, diagnostic.Descriptor.Category, diagnostic.GetMessage(CultureInfo.InvariantCulture),
                diagnostic.Severity, diagnostic.DefaultSeverity, true, diagnostic.WarningLevel,
                title: diagnostic.Descriptor.Title, location: Map(diagnostic.Location));
        }

        private Segment? Find(int position)
        {
            Segment? best = null;
            foreach (var s in _segments)
            {
                if (position >= s.Start && position < s.Start + s.Length && (best is null || s.Length < best.Length))
                {
                    best = s;
                }
            }

            return best;
        }

        internal sealed class Segment
        {
            public int Start;
            public int Length;
            public string Rule = "";
            public Location Origin = Location.None;

            /// <summary>Position in the original source text if it can be mapped character by character; otherwise -1.</summary>
            public int PreciseStart = -1;
        }
    }

    /// <summary>
    /// Reads <c>[Verify]</c> with the Spec calls in the method body.
    /// Attributes are recognized by the symbol from Selvage.Contracts, never by name alone.
    /// </summary>
    public static class AttributeContracts
    {
        private const string Contracts = "Selvage.Contracts";

        public static Lowering Lower(Compilation compilation, System.Action<Diagnostic> report, CancellationToken cancellationToken = default)
        {
            var declared = ImmutableArray.CreateBuilder<DeclaredRule>();
            var segments = new List<Lowering.Segment>();
            if (compilation.GetTypeByMetadataName("Selvage.VerifyAttribute") is null)
            {
                return new Lowering(compilation, null, segments, declared.ToImmutable());
            }

            var text = new StringBuilder();
            text.Append("// <auto-generated/> Generated by Selvage from contract attributes.\n#nullable disable\nnamespace SelvageGenerated\n{\n");
            int count = 0;
            foreach (var tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                SemanticModel? model = null;
                Orphans(compilation, tree, report, cancellationToken);
                foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    if (node.AttributeLists.Count == 0)
                    {
                        continue;
                    }

                    model ??= compilation.GetSemanticModel(tree);
                    if (model.GetDeclaredSymbol(node, cancellationToken) is IMethodSymbol method)
                    {
                        Read(compilation, method, node.Identifier.GetLocation(), declared, segments, text, ref count, report);
                    }
                }
            }

            if (count == 0)
            {
                return new Lowering(compilation, null, segments, declared.ToImmutable());
            }

            text.Append("}\n");
            var options = compilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions ?? CSharpParseOptions.Default;
            var generated = CSharpSyntaxTree.ParseText(text.ToString(), options, "Selvage.Generated.Contracts.g.cs", Encoding.UTF8, cancellationToken);
            return new Lowering(compilation.AddSyntaxTrees(generated), generated, segments, declared.ToImmutable());
        }

        private static void Read(Compilation compilation, IMethodSymbol method, Location location, ImmutableArray<DeclaredRule>.Builder declared,
            List<Lowering.Segment> segments, StringBuilder text, ref int count, System.Action<Diagnostic> report)
        {
            if (IsVerified(method))
            {
                ReadVerify(compilation, method, location, declared, segments, text, ref count, report);
            }
        }

        private static bool IsVerified(IMethodSymbol method)
            => method.GetAttributes().Any(a => a.AttributeClass is INamedTypeSymbol t && t.Name == "VerifyAttribute"
                && t.ContainingNamespace?.ToDisplayString() == "Selvage" && t.ContainingAssembly?.Name == Contracts);

        /// <summary>
        /// Clauses in a member without <c>[Verify]</c>. The compiler removes the calls, so without a
        /// diagnostic the rule would disappear without a trace.
        /// </summary>
        private static void Orphans(Compilation compilation, SyntaxTree tree, System.Action<Diagnostic> report, CancellationToken cancellationToken)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var call in SpecCalls(model, tree.GetRoot(cancellationToken)))
            {
                var member = call.Ancestors().OfType<MemberDeclarationSyntax>().First();
                var symbol = model.GetDeclaredSymbol(member, cancellationToken);
                if (!(symbol is IMethodSymbol method && IsVerified(method)))
                {
                    report(Diagnostic.Create(SelDiagnostics.OrphanedClause, call.GetLocation(), CalledName(call),
                        symbol?.Name ?? "this place"));
                }
            }
        }

        private static string CalledName(InvocationExpressionSyntax call)
            => call.Expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.ValueText
                : (call.Expression as SimpleNameSyntax)?.Identifier.ValueText ?? "";

        private static bool IsClauseName(string name) => name == "Requires" || name == "Ensures" || name == "State" || name == "Step";

        /// <summary>
        /// The statements of the contract block: the Spec calls at the start of the body. Constants and
        /// local functions may stand between them, because neither of them executes anything.
        /// </summary>
        private static HashSet<SyntaxNode> ContractBlock(SemanticModel model, SyntaxNode method)
        {
            var block = new HashSet<SyntaxNode>();
            foreach (var statement in (method as MethodDeclarationSyntax)?.Body?.Statements ?? default)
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
        public static IEnumerable<InvocationExpressionSyntax> SpecCalls(SemanticModel model, SyntaxNode method)
        {
            foreach (var call in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                // The name is only a cheap filter before the semantic model is asked; the symbol decides.
                if (IsClauseName(CalledName(call)) && model.GetSymbolInfo(call).Symbol is IMethodSymbol target && target.ContainingType?.Name == "Spec"
                    && target.ContainingNamespace?.ToDisplayString() == "Selvage" && target.ContainingAssembly?.Name == Contracts)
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

        private static void ReadVerify(Compilation compilation, IMethodSymbol method, Location location, ImmutableArray<DeclaredRule>.Builder declared,
            List<Lowering.Segment> segments, StringBuilder text, ref int count, System.Action<Diagnostic> report)
        {
            var id = VerifyId(method);
            string? problem = null;
            if (method.Parameters.Length < 1 || method.Parameters.Length > 5)
            {
                problem = "contracts on the method support one to five parameters";
            }
            else if (!method.IsStatic || method.IsGenericMethod || method.ContainingType.IsGenericType || method.ReturnsVoid)
            {
                problem = "only static, non-generic methods with a return value";
            }
            else if (!compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
            {
                problem = "the method must be visible within the assembly (at least internal)";
            }

            var syntax = method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (problem != null || syntax is null)
            {
                report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, location, method.Name, problem ?? "the source text of the method is missing"));
                return;
            }

            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            var transition = method.GetAttributes().FirstOrDefault(a => a.AttributeClass is INamedTypeSymbol t && t.Name == "TransitionAttribute"
                && t.ContainingNamespace?.ToDisplayString() == "Selvage" && t.ContainingAssembly?.Name == Contracts);
            string? stateClause = null;
            Location? stateLocation = null;
            ExpressionSyntax? stepClause = null;
            string? bounds = null;
            if (transition != null)
            {
                int Number(string key) => transition.NamedArguments.Where(a => a.Key == key).Select(a => a.Value.Value as int? ?? 0).FirstOrDefault();
                int states = Number("StateCount"), actions = Number("ActionCount"), initial = Number("InitialState");
                if (method.Parameters.Length != 2 || method.Parameters.Any(p => p.Type.SpecialType != SpecialType.System_Int32)
                    || method.ReturnType.SpecialType != SpecialType.System_Int32 || states < 1 || states > 64 || actions < 1 || actions > 64
                    || initial < 0 || initial >= states)
                {
                    report(Diagnostic.Create(SelDiagnostics.UnsupportedTarget, location, method.Name,
                        "[Transition] expects int Method(int state, int action), 1 to 64 states and actions and an initial state within the bounds"));
                    return;
                }

                var s0 = "@" + method.Parameters[0].Name;
                var a0 = "@" + method.Parameters[1].Name;
                bounds = "0 <= " + s0 + " && " + s0 + " < " + states.ToString(CultureInfo.InvariantCulture)
                    + " && 0 <= " + a0 + " && " + a0 + " < " + actions.ToString(CultureInfo.InvariantCulture);
            }

            var requires = new List<ExpressionSyntax>();
            var ensures = new List<ExpressionSyntax>();
            Location? ensuresLocation = null;
            string? resultName = null;
            var calls = SpecCalls(model, syntax).ToList();
            var contractBlock = ContractBlock(model, syntax);
            var misplaced = calls.Where(c => !contractBlock.Contains(c)).ToList();
            foreach (var call in misplaced)
            {
                report(Diagnostic.Create(SelDiagnostics.MisplacedClause, call.GetLocation(), method.Name, CalledName(call)));
            }

            if (misplaced.Count > 0)
            {
                return;
            }

            foreach (var call in calls)
            {
                var name = (model.GetSymbolInfo(call).Symbol as IMethodSymbol)?.Name;
                var argument = call.ArgumentList.Arguments.Count == 1 ? call.ArgumentList.Arguments[0].Expression : null;
                if (argument is null)
                {
                    continue; // The compiler reports the missing parameter itself.
                }

                if (name == "State" || name == "Step")
                {
                    if (transition is null || (name == "State" ? stateClause != null : stepClause != null))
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
                    if (one is null || !(((LambdaExpressionSyntax)argument).Body is ExpressionSyntax stateBody))
                    {
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), method.Name, "Spec.State expects a lambda of the form (int s) => condition"));
                        return;
                    }

                    // The lambda parameter stands for the state, i.e. the first parameter of the method.
                    stateClause = Inline(model, stateBody, one, method.Parameters[0].Name, out _);
                    stateLocation = argument.GetLocation();
                }
                else if (name == "Requires")
                {
                    requires.Add(argument);
                }
                else if (name == "Ensures")
                {
                    string? parameter = argument is ParenthesizedLambdaExpressionSyntax wide && wide.ParameterList.Parameters.Count == 1
                        ? wide.ParameterList.Parameters[0].Identifier.ValueText
                        : (argument as SimpleLambdaExpressionSyntax)?.Parameter.Identifier.ValueText;
                    if (parameter is null || !(((LambdaExpressionSyntax)argument).Body is ExpressionSyntax clause)
                        || (resultName != null && resultName != parameter))
                    {
                        report(Diagnostic.Create(SelDiagnostics.IncompleteRule, call.GetLocation(), method.Name, parameter != null && resultName != null && resultName != parameter
                            ? "all Spec.Ensures of a method name the return value the same ('" + resultName + "')"
                            : "Spec.Ensures expects a lambda of the form (long result) => condition"));
                        return;
                    }

                    // The clause is bound against the return type of the method; another type written in the
                    // lambda would be replaced without a word.
                    var written = ((IMethodSymbol)model.GetSymbolInfo(call).Symbol!).TypeArguments[0];
                    if (!SymbolEqualityComparer.Default.Equals(written, method.ReturnType))
                    {
                        var at = argument is ParenthesizedLambdaExpressionSyntax typed ? typed.ParameterList.Parameters[0].GetLocation() : argument.GetLocation();
                        report(Diagnostic.Create(SelDiagnostics.UnsupportedConversion, at, method.Name, "return value",
                            method.ReturnType.ToDisplayString(), written.ToDisplayString()));
                        return;
                    }

                    ensures.Add(clause);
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
            if (ensures.Count == 0 && stepClause is null)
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

            declared.Add(new DeclaredRule(id, method, location, method.Name, null, null, null, null, 1, new List<DeclaredExample>()));
            var format = SymbolDisplayFormat.FullyQualifiedFormat;
            var names = string.Join(", ", method.Parameters.Select(p => "@" + p.Name));
            var types = string.Join(", ", method.Parameters.Select(p => p.Type.ToDisplayString(format)).Concat(new[] { method.ReturnType.ToDisplayString(format) }));
            int start = text.Length;
            text.Append("    static class C").Append(count.ToString(CultureInfo.InvariantCulture)).Append("\n    {\n        static readonly object R = global::Selvage.Contracts.Verify.For<")
                .Append(types).Append(">(").Append(method.ContainingType.ToDisplayString(format)).Append(".@").Append(method.Name)
                .Append(").Rule(\"").Append(id).Append("\")");
            var inner = new List<Lowering.Segment>();
            if (requires.Count > 0 || bounds != null)
            {
                text.Append("\n            .Requires((").Append(names).Append(") => ");
                if (bounds != null)
                {
                    var whole = new Lowering.Segment { Start = text.Length, Rule = id, Origin = stateLocation ?? location };
                    text.Append("(").Append(bounds).Append(stateClause is null ? "" : " && (" + stateClause + ")").Append(")");
                    whole.Length = text.Length - whole.Start;
                    inner.Add(whole);
                    text.Append(requires.Count > 0 ? " && " : "");
                }

                for (var i = 0; i < requires.Count; i++)
                {
                    text.Append(i == 0 ? "(" : " && (");
                    inner.Add(Source(model, requires[i], id, text));
                    text.Append(")");
                }

                text.Append(")");
            }

            text.Append("\n            .Ensures((").Append(names).Append(", @").Append(resultName).Append(") => ");
            if (stepClause != null)
            {
                text.Append("(@").Append(resultName).Append(" == (");
                inner.Add(Source(model, stepClause, id, text));
                text.Append("))").Append(ensures.Count > 0 ? " && " : "");
            }

            for (var i = 0; i < ensures.Count; i++)
            {
                text.Append(i == 0 ? "(" : " && (");
                inner.Add(Source(model, ensures[i], id, text));
                text.Append(")");
            }

            text.Append(");\n    }\n");
            segments.Add(new Lowering.Segment { Start = start, Length = text.Length - start, Rule = id, Origin = location });
            segments.AddRange(inner);
            count++;
        }

        /// <summary>Copies an expression character for character so that diagnostics appear at the position in the method body.</summary>
        private static Lowering.Segment Source(SemanticModel model, ExpressionSyntax expression, string rule, StringBuilder text)
        {
            var source = Inline(model, expression, null, null, out var changed);
            var segment = new Lowering.Segment { Start = text.Length, Length = source.Length, Rule = rule, Origin = expression.GetLocation(), PreciseStart = changed ? -1 : expression.SpanStart };
            text.Append(source);
            return segment;
        }

        /// <summary>
        /// The expression as text for transfer into the contract: named constants (<c>const</c>)
        /// are replaced by their value, because the contract is bound outside the class, and
        /// optionally a lambda parameter by a parameter of the method. Enum types get their full name for
        /// the same reason, and an enum constant keeps its type.
        /// </summary>
        private static string Inline(SemanticModel model, ExpressionSyntax expression, string? from, string? to, out bool changed)
        {
            var replacements = new Dictionary<SyntaxNode, string>();
            foreach (var node in expression.DescendantNodesAndSelf().OfType<ExpressionSyntax>())
            {
                if (node is CastExpressionSyntax cast && model.GetTypeInfo(cast.Type).Type is INamedTypeSymbol { TypeKind: TypeKind.Enum } target)
                {
                    replacements[cast.Type] = target.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                }

                if (!(node is IdentifierNameSyntax) && !(node is MemberAccessExpressionSyntax))
                {
                    continue;
                }

                if (node.Parent is MemberAccessExpressionSyntax parent && parent.Name == node)
                {
                    continue; // The access as a whole is replaced.
                }

                var symbol = model.GetSymbolInfo(node).Symbol;
                object? constant = symbol is IFieldSymbol field && field.HasConstantValue ? field.ConstantValue
                    : symbol is ILocalSymbol local && local.HasConstantValue ? local.ConstantValue : null;
                var type = symbol is IFieldSymbol { Type: INamedTypeSymbol { TypeKind: TypeKind.Enum } named } ? named : null;
                if (type != null && constant != null)
                {
                    replacements[node] = "((" + type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + ")(" + System.Convert.ToString(constant, CultureInfo.InvariantCulture) + "))";
                }
                else if (constant is int number)
                {
                    replacements[node] = number < 0 ? "(" + number.ToString(CultureInfo.InvariantCulture) + ")" : number.ToString(CultureInfo.InvariantCulture);
                }
                else if (constant is long wide)
                {
                    replacements[node] = wide < 0 ? "(" + wide.ToString(CultureInfo.InvariantCulture) + "L)" : wide.ToString(CultureInfo.InvariantCulture) + "L";
                }
                else if (constant is bool flag)
                {
                    replacements[node] = flag ? "true" : "false";
                }
                else if (from != null && node is IdentifierNameSyntax name && name.Identifier.ValueText == from)
                {
                    replacements[node] = "@" + to;
                }
            }

            changed = replacements.Count > 0;
            if (!changed)
            {
                return expression.ToString();
            }

            // Outer matches first; a replaced node contains no further matches.
            var outer = replacements.Keys.Where(n => !n.Ancestors().Any(replacements.ContainsKey)).ToList();
            return expression.ReplaceNodes(outer, (node, _) =>
                (node.Parent is CastExpressionSyntax cast && cast.Type == node ? SyntaxFactory.ParseTypeName(replacements[node]) : SyntaxFactory.ParseExpression(replacements[node]))
                    .WithTriviaFrom(node)).ToString();
        }

    }
}
