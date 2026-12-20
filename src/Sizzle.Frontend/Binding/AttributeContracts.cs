using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Sizzle.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Sizzle.Frontend.Binding
{
    /// <summary>Ein Fachfall aus <c>[Example]</c>.</summary>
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

    /// <summary>Eine Regel, wie sie per Attribut an einer Methode erklaert ist.</summary>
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

        /// <summary>Der Methodenname im Quelltext. Dort erscheinen Pruefergebnisse.</summary>
        public Location Location { get; }
        public string? Title { get; }
        public string? Owner { get; }
        public string? Proof { get; }
        public string? Statement { get; }
        public string? Level { get; }
        public int Version { get; }
        public IReadOnlyList<DeclaredExample> Examples { get; }

        /// <summary>Wahr fuer Vertragsregeln aus <c>[Requires]</c> und <c>[Ensures]</c>.</summary>
        public bool IsContract => Statement is null;
    }

    /// <summary>
    /// Ergebnis der Absenkung: eine Compilation mit einem zusaetzlichen, erzeugten Quelltext, in dem
    /// jede Vertragsregel als <c>Verify.For(...).Rule(...).Requires(...).Ensures(...)</c> steht.
    /// Der Binder verarbeitet danach beide Schreibweisen mit derselben Uebersetzung.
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

        /// <summary>Der erzeugte Quelltext, falls es Vertragsregeln an Methoden gibt.</summary>
        public SyntaxTree? Tree => _tree;

        /// <summary>Regel, zu der eine Stelle im erzeugten Quelltext gehoert.</summary>
        public string? RuleAt(Location location)
            => location.SourceTree == _tree && _tree != null ? Find(location.SourceSpan.Start)?.Rule : null;

        /// <summary>Bildet eine Stelle im erzeugten Quelltext auf das Attribut oder die Methode ab.</summary>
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

        /// <summary>Dieselbe Diagnose am abgebildeten Ort.</summary>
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

            /// <summary>Position im Ursprungsquelltext, wenn Zeichen fuer Zeichen abgebildet werden kann; sonst -1.</summary>
            public int PreciseStart = -1;
        }
    }

    /// <summary>
    /// Liest <c>[Rule]</c>, <c>[Requires]</c>, <c>[Ensures]</c> und <c>[Example]</c> an Methoden.
    /// Attribute werden am Symbol aus Sizzle.Contracts erkannt, nie am Namen allein.
    /// </summary>
    public static class AttributeContracts
    {
        private const string Contracts = "Sizzle.Contracts";

        public static Lowering Lower(Compilation compilation, System.Action<Diagnostic> report, CancellationToken cancellationToken = default)
        {
            var declared = ImmutableArray.CreateBuilder<DeclaredRule>();
            var segments = new List<Lowering.Segment>();
            if (compilation.GetTypeByMetadataName(Contracts + ".RuleAttribute") is null)
            {
                return new Lowering(compilation, null, segments, declared.ToImmutable());
            }

            var text = new StringBuilder();
            text.Append("// <auto-generated/> Von Sizzle aus Vertragsattributen erzeugt.\n#nullable disable\nnamespace SizzleGenerated\n{\n");
            int count = 0;
            foreach (var tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                SemanticModel? model = null;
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
            var generated = CSharpSyntaxTree.ParseText(text.ToString(), options, "Sizzle.Generated.Contracts.g.cs", Encoding.UTF8, cancellationToken);
            return new Lowering(compilation.AddSyntaxTrees(generated), generated, segments, declared.ToImmutable());
        }

        private static bool Is(AttributeData attribute, string name)
            => attribute.AttributeClass is INamedTypeSymbol type && type.Name == name
               && type.ContainingNamespace?.ToDisplayString() == Contracts && type.ContainingAssembly?.Name == Contracts;

        private static string? Named(AttributeData attribute, string name)
        {
            foreach (var pair in attribute.NamedArguments)
            {
                if (pair.Key == name)
                {
                    return Text(pair.Value);
                }
            }

            return null;
        }

        private static string? Text(TypedConstant constant)
        {
            if (constant.Kind == TypedConstantKind.Array || constant.IsNull)
            {
                return null;
            }

            switch (constant.Value)
            {
                case bool b: return b ? "true" : "false";
                case string s: return s;
                case System.IFormattable f: return f.ToString(null, CultureInfo.InvariantCulture);
                default: return constant.Value?.ToString();
            }
        }

        private static void Read(Compilation compilation, IMethodSymbol method, Location location, ImmutableArray<DeclaredRule>.Builder declared,
            List<Lowering.Segment> segments, StringBuilder text, ref int count, System.Action<Diagnostic> report)
        {
            var attributes = method.GetAttributes();
            var verify = attributes.FirstOrDefault(a => a.AttributeClass is INamedTypeSymbol t && t.Name == "VerifyAttribute"
                && t.ContainingNamespace?.ToDisplayString() == "Sizzle" && t.ContainingAssembly?.Name == Contracts);
            if (verify != null)
            {
                ReadVerify(compilation, method, location, declared, segments, text, ref count, report);
                return;
            }

            var rules = attributes.Where(a => Is(a, "RuleAttribute")).ToList();
            var requires = attributes.FirstOrDefault(a => Is(a, "RequiresAttribute"));
            var ensures = attributes.FirstOrDefault(a => Is(a, "EnsuresAttribute"));
            var examples = attributes.Where(a => Is(a, "ExampleAttribute")).ToList();
            if (rules.Count == 0)
            {
                if (requires != null || ensures != null || examples.Count > 0)
                {
                    report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, "?", "[Requires], [Ensures] und [Example] brauchen ein [Rule(\"...\")] an derselben Methode"));
                }

                return;
            }

            DeclaredRule? contract = null;
            foreach (var rule in rules)
            {
                var id = rule.ConstructorArguments.Length == 1 ? rule.ConstructorArguments[0].Value as string : null;
                if (id is null)
                {
                    report(Diagnostic.Create(SzDiagnostics.InvalidRuleId, AttributeLocation(rule, location), ""));
                    continue;
                }

                if (!SizzleRuleId.IsValid(id))
                {
                    report(Diagnostic.Create(SzDiagnostics.InvalidRuleId, AttributeLocation(rule, location), ": '" + id + "'"));
                    continue;
                }

                var own = new List<DeclaredExample>();
                foreach (var example in examples)
                {
                    var scope = Named(example, "Rule");
                    if (scope != null && scope != id)
                    {
                        continue;
                    }

                    var arguments = example.ConstructorArguments.Length == 1 && example.ConstructorArguments[0].Kind == TypedConstantKind.Array
                        ? example.ConstructorArguments[0].Values.Select(Text).ToList()
                        : new List<string?>();
                    if (arguments.Count != method.Parameters.Length || arguments.Any(a => a is null))
                    {
                        report(Diagnostic.Create(SzDiagnostics.IncompleteRule, AttributeLocation(example, location), id,
                            "[Example] braucht genau einen Wert je Parameter (" + method.Parameters.Length.ToString(CultureInfo.InvariantCulture) + ")"));
                        continue;
                    }

                    string? returns = null;
                    foreach (var pair in example.NamedArguments)
                    {
                        if (pair.Key == "Returns")
                        {
                            returns = Text(pair.Value);
                        }
                    }

                    if (returns is null)
                    {
                        report(Diagnostic.Create(SzDiagnostics.IncompleteRule, AttributeLocation(example, location), id, "[Example] braucht Returns = <erwarteter Wert>"));
                        continue;
                    }

                    own.Add(new DeclaredExample(arguments.Select(a => a!).ToList(), returns, Named(example, "Note")));
                }

                int version = 1;
                foreach (var pair in rule.NamedArguments)
                {
                    if (pair.Key == "Version" && pair.Value.Value is int v)
                    {
                        version = v;
                    }
                }

                var item = new DeclaredRule(id, method, location, Named(rule, "Title"), Named(rule, "Owner"), Named(rule, "Proof"),
                    Named(rule, "Statement"), Named(rule, "Level"), version, own);
                declared.Add(item);
                if (item.IsContract)
                {
                    if (contract != null)
                    {
                        report(Diagnostic.Create(SzDiagnostics.IncompleteRule, AttributeLocation(rule, location), id,
                            "eine Methode traegt hoechstens eine Vertragsregel; weitere Regeln brauchen Statement = \"Spec....\""));
                    }
                    else
                    {
                        contract = item;
                    }
                }
            }

            if (contract is null)
            {
                if (requires != null || ensures != null)
                {
                    report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, rules.Count > 0 ? "?" : "",
                        "[Requires] und [Ensures] gehoeren zu einer Regel ohne Statement"));
                }

                return;
            }

            if (ensures is null)
            {
                report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, contract.Id, "die Nachbedingung ([Ensures]) fehlt"));
                return;
            }

            string? problem = null;
            if (method.Parameters.Length < 1 || method.Parameters.Length > 3)
            {
                problem = "Vertraege an der Methode unterstuetzen ein bis drei Parameter";
            }
            else if (method.Parameters.Any(p => p.Name == "result"))
            {
                problem = "ein Parameter heisst 'result'; dieser Name bezeichnet in [Ensures] den Rueckgabewert";
            }
            else if (!method.IsStatic || method.IsGenericMethod || method.ContainingType.IsGenericType || method.ReturnsVoid)
            {
                problem = "nur statische, nicht generische Methoden mit Rueckgabewert";
            }
            else if (!compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
            {
                problem = "die Methode muss innerhalb der Assembly sichtbar sein (mindestens internal)";
            }

            if (problem != null)
            {
                report(Diagnostic.Create(SzDiagnostics.UnsupportedTarget, location, contract.Id, problem));
                return;
            }

            // static readonly object R<n> = Verify.For<T...>(Typ.Methode).Rule("ID").Requires((a, b) => ...).Ensures((a, b, result) => ...);
            var format = SymbolDisplayFormat.FullyQualifiedFormat;
            var names = string.Join(", ", method.Parameters.Select(p => "@" + p.Name));
            var types = string.Join(", ", method.Parameters.Select(p => p.Type.ToDisplayString(format)).Concat(new[] { method.ReturnType.ToDisplayString(format) }));
            int start = text.Length;
            text.Append("    static class C").Append(count.ToString(CultureInfo.InvariantCulture)).Append("\n    {\n        static readonly object R = global::Sizzle.Contracts.Verify.For<")
                .Append(types).Append(">(").Append(method.ContainingType.ToDisplayString(format)).Append(".@").Append(method.Name)
                .Append(").Rule(\"").Append(contract.Id).Append("\")");
            var inner = new List<Lowering.Segment>();
            if (requires != null)
            {
                text.Append("\n            .Requires((").Append(names).Append(") => ");
                inner.Add(Expression(requires, contract.Id, location, text));
                text.Append(")");
            }

            text.Append("\n            .Ensures((").Append(names).Append(", result) => ");
            inner.Add(Expression(ensures, contract.Id, location, text));
            text.Append(");\n    }\n");
            segments.Add(new Lowering.Segment { Start = start, Length = text.Length - start, Rule = contract.Id, Origin = location });
            segments.AddRange(inner);
            count++;
        }

        /// <summary>Die Aufrufe von <c>Sizzle.Spec</c> im Rumpf einer Methode, in Quelltextreihenfolge.</summary>
        public static IEnumerable<InvocationExpressionSyntax> SpecCalls(SemanticModel model, SyntaxNode method)
        {
            foreach (var call in method.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (model.GetSymbolInfo(call).Symbol is IMethodSymbol target && target.ContainingType?.Name == "Spec"
                    && target.ContainingNamespace?.ToDisplayString() == "Sizzle" && target.ContainingAssembly?.Name == Contracts)
                {
                    yield return call;
                }
            }
        }

        /// <summary>Die interne Kennung einer mit [Verify] markierten Methode: aus dem Namen abgeleitet und stabil.</summary>
        public static string VerifyId(IMethodSymbol method)
        {
            var name = new string(method.Name.ToUpperInvariant().Where(c => (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')).Take(11).ToArray());
            if (name.Length == 0 || name[0] < 'A')
            {
                name = "V" + name;
            }

            var signature = method.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(signature));
                return name + hash[0].ToString("X2", CultureInfo.InvariantCulture) + hash[1].ToString("X2", CultureInfo.InvariantCulture);
            }
        }

        private static void ReadVerify(Compilation compilation, IMethodSymbol method, Location location, ImmutableArray<DeclaredRule>.Builder declared,
            List<Lowering.Segment> segments, StringBuilder text, ref int count, System.Action<Diagnostic> report)
        {
            var id = VerifyId(method);
            string? problem = null;
            if (method.Parameters.Length < 1 || method.Parameters.Length > 5)
            {
                problem = "Vertraege an der Methode unterstuetzen ein bis fuenf Parameter";
            }
            else if (!method.IsStatic || method.IsGenericMethod || method.ContainingType.IsGenericType || method.ReturnsVoid)
            {
                problem = "nur statische, nicht generische Methoden mit Rueckgabewert";
            }
            else if (!compilation.IsSymbolAccessibleWithin(method, compilation.Assembly))
            {
                problem = "die Methode muss innerhalb der Assembly sichtbar sein (mindestens internal)";
            }

            var syntax = method.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax();
            if (problem != null || syntax is null)
            {
                report(Diagnostic.Create(SzDiagnostics.UnsupportedTarget, location, method.Name, problem ?? "der Quelltext der Methode fehlt"));
                return;
            }

            var model = compilation.GetSemanticModel(syntax.SyntaxTree);
            var transition = method.GetAttributes().FirstOrDefault(a => a.AttributeClass is INamedTypeSymbol t && t.Name == "TransitionAttribute"
                && t.ContainingNamespace?.ToDisplayString() == "Sizzle" && t.ContainingAssembly?.Name == Contracts);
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
                    report(Diagnostic.Create(SzDiagnostics.UnsupportedTarget, location, method.Name,
                        "[Transition] erwartet int Methode(int zustand, int aktion), 1 bis 64 Zustaende und Aktionen und einen Startzustand innerhalb der Grenzen"));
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
            foreach (var call in SpecCalls(model, syntax))
            {
                var name = (model.GetSymbolInfo(call).Symbol as IMethodSymbol)?.Name;
                var argument = call.ArgumentList.Arguments.Count == 1 ? call.ArgumentList.Arguments[0].Expression : null;
                if (argument is null)
                {
                    continue; // Der Compiler meldet den fehlenden Parameter selbst.
                }

                if (name == "State" || name == "Step")
                {
                    if (transition is null || (name == "State" ? stateClause != null : stepClause != null))
                    {
                        report(Diagnostic.Create(SzDiagnostics.IncompleteRule, call.GetLocation(), method.Name, transition is null
                            ? "Spec." + name + " gehoert zu einer Methode mit [Transition]"
                            : "Spec." + name + " steht hoechstens einmal je Methode"));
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
                        report(Diagnostic.Create(SzDiagnostics.IncompleteRule, call.GetLocation(), method.Name, "Spec.State erwartet ein Lambda der Form (int s) => Bedingung"));
                        return;
                    }

                    // Der Lambda-Parameter steht fuer den Zustand, also den ersten Parameter der Methode.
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
                        report(Diagnostic.Create(SzDiagnostics.IncompleteRule, call.GetLocation(), method.Name, parameter != null && resultName != null && resultName != parameter
                            ? "alle Spec.Ensures einer Methode benennen den Rueckgabewert gleich ('" + resultName + "')"
                            : "Spec.Ensures erwartet ein Lambda der Form (long result) => Bedingung"));
                        return;
                    }

                    ensures.Add(clause);
                    ensuresLocation ??= argument.GetLocation();
                    resultName = parameter;
                }
            }

            if (transition != null && stepClause is null)
            {
                report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, method.Name, "zu [Transition] fehlt Spec.Step mit dem erwarteten Folgewert"));
                return;
            }

            resultName ??= stepClause != null ? "result" : null;
            if (ensures.Count == 0 && stepClause is null)
            {
                report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, method.Name, "die Nachbedingung (Spec.Ensures) fehlt"));
                return;
            }

            if (method.Parameters.Any(p => p.Name == resultName))
            {
                report(Diagnostic.Create(SzDiagnostics.IncompleteRule, ensuresLocation ?? location, method.Name,
                    "der Lambda-Parameter von Spec.Ensures heisst wie ein Parameter der Methode"));
                return;
            }

            declared.Add(new DeclaredRule(id, method, location, method.Name, null, null, null, null, 1, new List<DeclaredExample>()));
            var format = SymbolDisplayFormat.FullyQualifiedFormat;
            var names = string.Join(", ", method.Parameters.Select(p => "@" + p.Name));
            var types = string.Join(", ", method.Parameters.Select(p => p.Type.ToDisplayString(format)).Concat(new[] { method.ReturnType.ToDisplayString(format) }));
            int start = text.Length;
            text.Append("    static class C").Append(count.ToString(CultureInfo.InvariantCulture)).Append("\n    {\n        static readonly object R = global::Sizzle.Contracts.Verify.For<")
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

        /// <summary>Uebernimmt einen Ausdruck zeichengenau, damit Diagnosen an der Stelle im Methodenrumpf erscheinen.</summary>
        private static Lowering.Segment Source(SemanticModel model, ExpressionSyntax expression, string rule, StringBuilder text)
        {
            var source = Inline(model, expression, null, null, out var changed);
            var segment = new Lowering.Segment { Start = text.Length, Length = source.Length, Rule = rule, Origin = expression.GetLocation(), PreciseStart = changed ? -1 : expression.SpanStart };
            text.Append(source);
            return segment;
        }

        /// <summary>
        /// Der Ausdruck als Text fuer die Uebertragung in den Vertrag: benannte Konstanten (<c>const</c>)
        /// werden durch ihren Wert ersetzt, weil der Vertrag ausserhalb der Klasse gebunden wird, und
        /// optional ein Lambda-Parameter durch einen Parameter der Methode.
        /// </summary>
        private static string Inline(SemanticModel model, ExpressionSyntax expression, string? from, string? to, out bool changed)
        {
            var replacements = new Dictionary<SyntaxNode, string>();
            foreach (var node in expression.DescendantNodesAndSelf().OfType<ExpressionSyntax>())
            {
                if (!(node is IdentifierNameSyntax) && !(node is MemberAccessExpressionSyntax))
                {
                    continue;
                }

                if (node.Parent is MemberAccessExpressionSyntax parent && parent.Name == node)
                {
                    continue; // Der Zugriff als Ganzes wird ersetzt.
                }

                var symbol = model.GetSymbolInfo(node).Symbol;
                object? constant = symbol is IFieldSymbol field && field.HasConstantValue ? field.ConstantValue
                    : symbol is ILocalSymbol local && local.HasConstantValue ? local.ConstantValue : null;
                if (constant is int number)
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

            // Aeussere Treffer zuerst; ein ersetzter Knoten enthaelt keine weiteren Treffer.
            var outer = replacements.Keys.Where(n => !n.Ancestors().Any(replacements.ContainsKey)).ToList();
            return expression.ReplaceNodes(outer, (node, _) =>
                SyntaxFactory.ParseExpression(replacements[node]).WithTriviaFrom(node)).ToString();
        }

        private static Lowering.Segment Expression(AttributeData attribute, string rule, Location fallback, StringBuilder text)
        {
            var value = attribute.ConstructorArguments.Length == 1 ? attribute.ConstructorArguments[0].Value as string : null;
            var expression = string.IsNullOrWhiteSpace(value) ? "default(bool) /* leer */" : value!;
            var segment = new Lowering.Segment { Start = text.Length, Length = expression.Length, Rule = rule, Origin = AttributeLocation(attribute, fallback) };

            // Bei einem einfachen Zeichenkettenliteral ohne Escape-Folgen laesst sich jede Stelle zeichengenau abbilden.
            if (attribute.ApplicationSyntaxReference?.GetSyntax() is AttributeSyntax syntax && syntax.ArgumentList?.Arguments.Count > 0
                && syntax.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax literal
                && literal.Token.IsKind(SyntaxKind.StringLiteralToken) && literal.Token.Text.Length == expression.Length + 2
                && literal.Token.Text[0] == '"')
            {
                segment.Origin = literal.GetLocation();
                segment.PreciseStart = literal.Token.SpanStart + 1;
            }

            text.Append(expression);
            return segment;
        }

        private static Location AttributeLocation(AttributeData attribute, Location fallback)
            => attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation() ?? fallback;
    }
}
