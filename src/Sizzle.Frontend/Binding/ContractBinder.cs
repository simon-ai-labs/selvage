using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Sizzle.Frontend.Ir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Sizzle.Frontend.Binding
{
    /// <summary>Eine gebundene Regel samt Quellort. Der Quellort ist reine Diagnoseinformation.</summary>
    public sealed class BoundRule
    {
        public BoundRule(IrRule rule, Location location, IMethodSymbol targetSymbol)
        {
            Rule = rule; Location = location; TargetSymbol = targetSymbol;
        }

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

        /// <summary>Alle per Attribut an Methoden erklaerten Regeln, auch benannte Aussagen ohne Vertrag.</summary>
        public ImmutableArray<DeclaredRule> Declared { get; }

        public ImmutableArray<BoundRule> Rules { get; }
        public ImmutableArray<Diagnostic> Diagnostics { get; }
    }

    /// <summary>
    /// Liest Regeln aus den aufgeloesten Operationen eines Vertragsprojekts (LS-14).
    /// Regelaufrufe werden ausschliesslich an den API-Symbolen von Sizzle.Contracts erkannt,
    /// nie am Namen allein. Das Vertragsprogramm wird nicht ausgefuehrt.
    /// </summary>
    public static class ContractBinder
    {
        private const string ContractsNamespace = "Sizzle.Contracts";

        public static BindingResult Bind(Compilation compilation, CancellationToken cancellationToken = default)
        {
            var rules = ImmutableArray.CreateBuilder<BoundRule>();
            var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();

            // Vertraege an Methoden ([Rule], [Requires], [Ensures]) werden in dieselbe Aufrufkette abgesenkt.
            var lowering = AttributeContracts.Lower(compilation, diagnostics.Add, cancellationToken);
            compilation = lowering.Compilation;
            if (lowering.Tree != null)
            {
                foreach (var error in compilation.GetSemanticModel(lowering.Tree).GetDiagnostics(null, cancellationToken)
                             .Where(d => d.Severity == DiagnosticSeverity.Error))
                {
                    diagnostics.Add(Diagnostic.Create(SzDiagnostics.UnsupportedConstruct, lowering.Map(error.Location),
                        lowering.RuleAt(error.Location) ?? "?", error.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));
                }
            }

            foreach (var tree in compilation.SyntaxTrees.OrderBy(t => t.FilePath, System.StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot(cancellationToken).DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (model.GetOperation(node, cancellationToken) is IInvocationOperation invocation && IsRuleCall(invocation))
                    {
                        var bound = BindRule(invocation, d => diagnostics.Add(lowering.Map(d)));
                        if (bound != null)
                        {
                            rules.Add(new BoundRule(bound.Rule, lowering.Map(bound.Location), bound.TargetSymbol));
                        }
                    }
                }
            }

            foreach (var group in rules.GroupBy(r => r.Rule.Id, System.StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                foreach (var duplicate in group)
                {
                    diagnostics.Add(Diagnostic.Create(SzDiagnostics.DuplicateRuleId, duplicate.Location, group.Key));
                }
            }

            var unique = rules.GroupBy(r => r.Rule.Id, System.StringComparer.Ordinal).Where(g => g.Count() == 1).Select(g => g.First())
                .OrderBy(r => r.Rule.Id, System.StringComparer.Ordinal).ToImmutableArray();
            foreach (var group in lowering.Declared.GroupBy(r => r.Id, System.StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                foreach (var duplicate in group)
                {
                    if (!diagnostics.Any(d => d.Id == SzDiagnostics.DuplicateRuleId.Id && d.Location == duplicate.Location))
                    {
                        diagnostics.Add(Diagnostic.Create(SzDiagnostics.DuplicateRuleId, duplicate.Location, group.Key));
                    }
                }
            }

            return new BindingResult(unique, diagnostics.Distinct().ToImmutableArray(), lowering.Declared);
        }

        /// <summary>True fuer <c>MethodTarget&lt;...&gt;.Rule(string)</c> aus Sizzle.Contracts.</summary>
        public static bool IsRuleCall(IInvocationOperation invocation)
            => invocation.TargetMethod.Name == "Rule" && IsContractsType(invocation.TargetMethod.ContainingType, "MethodTarget");

        private static bool IsContractsType(INamedTypeSymbol? type, string name)
            => type != null && type.Name == name && type.ContainingNamespace?.ToDisplayString() == ContractsNamespace
               && type.ContainingAssembly?.Name == ContractsNamespace;

        /// <summary>Bindet die Regel, deren Kette beim gegebenen <c>Rule</c>-Aufruf beginnt.</summary>
        public static BoundRule? BindRule(IInvocationOperation ruleCall, System.Action<Diagnostic> report)
        {
            var location = ruleCall.Syntax.GetLocation();
            var errors = false;
            void Report(Diagnostic d)
            {
                errors = true;
                report(d);
            }

            // 1. Regel-ID: muss ein Literal sein, damit sie ohne Ausfuehrung feststeht.
            var idArgument = ruleCall.Arguments[0].Value;
            var id = idArgument is ILiteralOperation && idArgument.ConstantValue.HasValue ? idArgument.ConstantValue.Value as string : null;
            if (id is null)
            {
                Report(Diagnostic.Create(SzDiagnostics.InvalidRuleId, idArgument.Syntax.GetLocation(), ""));
                id = "?";
            }
            else if (!SizzleRuleId.IsValid(id))
            {
                Report(Diagnostic.Create(SzDiagnostics.InvalidRuleId, idArgument.Syntax.GetLocation(), ": '" + id + "'"));
            }

            // 2. Zielmethode: Verify.For(<statische Methodengruppe>).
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
                    Report(Diagnostic.Create(SzDiagnostics.UnsupportedTarget, forCall.Arguments[0].Syntax.GetLocation(), id,
                        "Verify.For erwartet direkt eine statische Methodengruppe, keinen Lambda-Ausdruck und keine Variable"));
                }
            }
            else
            {
                Report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, id, "Rule muss direkt auf Verify.For(...) folgen"));
            }

            IrTarget? irTarget = null;
            if (target != null)
            {
                irTarget = BindTarget(target, id, ruleCall.Instance!.Syntax.GetLocation(), Report);
            }

            // 3. Klauseln: die Aufrufkette oberhalb von Rule.
            IOperation current = ruleCall;
            IAnonymousFunctionOperation? requires = null, ensures = null;
            while (current.Parent is IInvocationOperation next && ReferenceEquals(next.Instance, current)
                   && IsContractsType(next.TargetMethod.ContainingType, "RuleBuilder"))
            {
                var lambda = Unwrap(next.Arguments[0].Value) as IAnonymousFunctionOperation;
                if (lambda is null)
                {
                    Report(Diagnostic.Create(SzDiagnostics.UnsupportedConstruct, next.Arguments[0].Syntax.GetLocation(), id, "Praedikat ist kein Lambda-Ausdruck"));
                }
                else if (next.TargetMethod.Name == "Requires")
                {
                    if (requires != null)
                    {
                        Report(Diagnostic.Create(SzDiagnostics.IncompleteRule, next.Syntax.GetLocation(), id, "Requires ist mehrfach angegeben"));
                    }

                    requires = lambda;
                }
                else if (next.TargetMethod.Name == "Ensures")
                {
                    if (ensures != null)
                    {
                        Report(Diagnostic.Create(SzDiagnostics.IncompleteRule, next.Syntax.GetLocation(), id, "Ensures ist mehrfach angegeben"));
                    }

                    ensures = lambda;
                }

                current = next;
            }

            if (ensures is null && !errors)
            {
                Report(Diagnostic.Create(SzDiagnostics.IncompleteRule, location, id, "die Nachbedingung (Ensures) fehlt"));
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
                // Sollte nach erfolgreicher Uebersetzung nicht vorkommen; dann aber niemals stillschweigend.
                Report(Diagnostic.Create(SzDiagnostics.UnsupportedConstruct, location, id, string.Join("; ", typeErrors)));
                return null;
            }

            return new BoundRule(rule, location, target!);
        }

        /// <summary>Ziel einer per Attribut erklaerten Regel; <c>null</c>, wenn die Methode ausserhalb des Profils liegt.</summary>
        public static IrTarget? TargetOf(IMethodSymbol method, System.Action<string>? problem = null)
            => BindTarget(method, "?", Location.None, d => problem?.Invoke(d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)));

        private static IrTarget? BindTarget(IMethodSymbol method, string id, Location location, System.Action<Diagnostic> report)
        {
            string? problem = null;
            if (!method.IsStatic)
            {
                problem = "'" + method.Name + "' ist keine statische Methode";
            }
            else if (method.IsGenericMethod || method.ContainingType.IsGenericType)
            {
                problem = "generische Methoden und Typen sind im ersten Profil nicht zugelassen";
            }
            else if (method.MethodKind != MethodKind.Ordinary)
            {
                problem = "'" + method.Name + "' ist keine gewoehnliche Methode";
            }
            else if (method.IsExtern || method.IsAsync)
            {
                problem = "extern und async sind nicht zugelassen";
            }
            else if (method.Parameters.Any(p => p.RefKind != RefKind.None) || method.ReturnsByRef || method.ReturnsByRefReadonly)
            {
                problem = "ref-, out- und in-Parameter sind nicht zugelassen";
            }

            var parameters = new List<IrType>();
            if (problem is null)
            {
                foreach (var p in method.Parameters)
                {
                    var t = MapType(p.Type);
                    if (t is null)
                    {
                        problem = "Parametertyp " + p.Type.ToDisplayString() + " liegt ausserhalb des Profils (bool, int, long)";
                        break;
                    }

                    parameters.Add(t.Value);
                }
            }

            var returns = MapType(method.ReturnType);
            if (problem is null && returns is null)
            {
                problem = "Rueckgabetyp " + method.ReturnType.ToDisplayString() + " liegt ausserhalb des Profils (bool, int, long)";
            }

            if (problem != null)
            {
                report(Diagnostic.Create(SzDiagnostics.UnsupportedTarget, location, id, problem));
                return null;
            }

            return new IrTarget(method.ContainingAssembly.Name, MetadataName(method.ContainingType), method.MetadataName, parameters, returns!.Value);
        }

        internal static IrType? MapType(ITypeSymbol? type)
        {
            switch (type?.SpecialType)
            {
                case SpecialType.System_Boolean: return IrType.Bool;
                case SpecialType.System_Int32: return IrType.Int32;
                case SpecialType.System_Int64: return IrType.Int64;
                default: return null;
            }
        }

        /// <summary>Metadatenname mit Namensraum, verschachtelte Typen mit '/' wie in <c>leancil list</c>.</summary>
        public static string MetadataName(INamedTypeSymbol type)
        {
            if (type.ContainingType != null)
            {
                return MetadataName(type.ContainingType) + "/" + type.MetadataName;
            }

            var ns = type.ContainingNamespace;
            return ns is null || ns.IsGlobalNamespace ? type.MetadataName : ns.ToDisplayString() + "." + type.MetadataName;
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

    /// <summary>Uebertraegt einen gebundenen Lambda-Rumpf Knoten fuer Knoten in die Vertragsdarstellung.</summary>
    internal sealed class ExpressionTranslator
    {
        private readonly string _rule;
        private readonly IrTarget _target;
        private readonly System.Action<Diagnostic> _report;
        private IMethodSymbol? _lambda;
        private bool _hasResult;

        public ExpressionTranslator(string rule, IrTarget target, System.Action<Diagnostic> report)
        {
            _rule = rule; _target = target; _report = report;
        }

        public IrExpr? TranslateLambda(IAnonymousFunctionOperation lambda, bool hasResult)
        {
            _lambda = lambda.Symbol;
            _hasResult = hasResult;
            var expected = _target.Parameters.Count + (hasResult ? 1 : 0);
            if (lambda.Symbol.Parameters.Length != expected)
            {
                Unsupported(lambda.Syntax, "Praedikat mit unerwarteter Parameterzahl");
                return null;
            }

            var statements = lambda.Body.Operations;
            if (statements.Length != 1 || !(statements[0] is IReturnOperation ret) || ret.ReturnedValue is null)
            {
                Unsupported(lambda.Syntax, "Praedikat mit Anweisungsblock");
                return null;
            }

            var body = Translate(ret.ReturnedValue);
            if (body != null && body.Type != IrType.Bool)
            {
                Unsupported(ret.ReturnedValue.Syntax, "Praedikat ohne Bool-Ergebnis");
                return null;
            }

            return body;
        }

        private IrExpr? Translate(IOperation op)
        {
            if (op.Type?.TypeKind == TypeKind.Dynamic || op is IDynamicInvocationOperation || op is IDynamicMemberReferenceOperation)
            {
                _report(Diagnostic.Create(SzDiagnostics.Dynamic, op.Syntax.GetLocation(), _rule));
                return null;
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
                        Unsupported(op.Syntax, "Konditional mit verschiedenen Zweigtypen");
                        return null;
                    }

                    return IrExpr.Cond(a.Type, c, a, b);
                }

                case IUnaryOperation unary:
                    return TranslateUnary(unary);

                case IBinaryOperation binary:
                    return TranslateBinary(binary);

                case IInvocationOperation invocation:
                    _report(Diagnostic.Create(SzDiagnostics.UnknownCall, op.Syntax.GetLocation(), _rule, invocation.TargetMethod.ToDisplayString(SymbolDisplayFormat.CSharpShortErrorMessageFormat)));
                    return null;

                case IObjectCreationOperation _:
                case IPropertyReferenceOperation _:
                    if (!op.ConstantValue.HasValue)
                    {
                        _report(Diagnostic.Create(SzDiagnostics.UnknownCall, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                        return null;
                    }

                    break;
            }

            // Literale und Compilerkonstanten wie long.MaxValue oder benannte const-Felder.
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
                _report(Diagnostic.Create(SzDiagnostics.Capture, op.Syntax.GetLocation(), _rule, op.Syntax.ToString()));
                return null;
            }

            Unsupported(op.Syntax, Describe(op));
            return null;
        }

        private IrExpr? TranslateConstant(IOperation op)
        {
            var type = ContractBinder.MapType(op.Type);
            var value = op.ConstantValue.Value;
            switch (type)
            {
                case IrType.Bool when value is bool b: return IrExpr.Bool(b);
                case IrType.Int32 when value is int i: return IrExpr.Int32(i);
                case IrType.Int64 when value is long l: return IrExpr.Int64(l);
                default: return null;
            }
        }

        private IrExpr? TranslateParameter(IParameterReferenceOperation parameter)
        {
            if (!SymbolEqualityComparer.Default.Equals(parameter.Parameter.ContainingSymbol, _lambda))
            {
                _report(Diagnostic.Create(SzDiagnostics.Capture, parameter.Syntax.GetLocation(), _rule, parameter.Parameter.Name));
                return null;
            }

            var ordinal = parameter.Parameter.Ordinal;
            if (_hasResult && ordinal == _target.Parameters.Count)
            {
                return IrExpr.Result(_target.Returns);
            }

            return IrExpr.Param(ordinal, _target.Parameters[ordinal]);
        }

        private IrExpr? TranslateConversion(IConversionOperation conversion)
        {
            var from = conversion.Operand.Type;
            var to = conversion.Type;
            var common = conversion.Conversion;
            if (common.IsUserDefined || conversion.OperatorMethod != null)
            {
                _report(Diagnostic.Create(SzDiagnostics.UnsupportedConversion, conversion.Syntax.GetLocation(), _rule, "benutzerdefinierte", Show(from), Show(to)));
                return null;
            }

            // Ein konstanter Operand wird mit seinem Zieltyp uebernommen, zum Beispiel 0 als long.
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
            if (common.IsIdentity && source != null)
            {
                return Translate(conversion.Operand);
            }

            if (source == IrType.Int32 && target == IrType.Int64 && common.IsNumeric)
            {
                var operand = Translate(conversion.Operand);
                return operand is null ? null : IrExpr.Widen(operand);
            }

            var kind = source == IrType.Int64 && target == IrType.Int32 ? "verengende" : common.IsImplicit ? "implizite" : "explizite";
            _report(Diagnostic.Create(SzDiagnostics.UnsupportedConversion, conversion.Syntax.GetLocation(), _rule, kind, Show(from), Show(to)));
            return null;
        }

        private IrExpr? TranslateUnary(IUnaryOperation unary)
        {
            if (unary.OperatorMethod != null)
            {
                _report(Diagnostic.Create(SzDiagnostics.OverloadedOperator, unary.Syntax.GetLocation(), _rule, unary.OperatorMethod.Name));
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

            if (unary.OperatorKind == UnaryOperatorKind.Minus && operand.Type != IrType.Bool && ContractBinder.MapType(unary.Type) == operand.Type)
            {
                return IrExpr.Unary(IrOp.Neg, operand.Type, unary.IsChecked, operand);
            }

            Unsupported(unary.Syntax, "Operator " + unary.OperatorKind);
            return null;
        }

        private IrExpr? TranslateBinary(IBinaryOperation binary)
        {
            if (binary.OperatorMethod != null)
            {
                _report(Diagnostic.Create(SzDiagnostics.OverloadedOperator, binary.Syntax.GetLocation(), _rule, binary.OperatorMethod.Name));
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

            IrOp op;
            switch (binary.OperatorKind)
            {
                case BinaryOperatorKind.Add: op = IrOp.Add; break;
                case BinaryOperatorKind.Subtract: op = IrOp.Sub; break;
                case BinaryOperatorKind.Equals: op = IrOp.Eq; break;
                case BinaryOperatorKind.NotEquals: op = IrOp.Ne; break;
                case BinaryOperatorKind.LessThan: op = IrOp.Lt; break;
                case BinaryOperatorKind.LessThanOrEqual: op = IrOp.Le; break;
                case BinaryOperatorKind.GreaterThan: op = IrOp.Gt; break;
                case BinaryOperatorKind.GreaterThanOrEqual: op = IrOp.Ge; break;
                case BinaryOperatorKind.ConditionalAnd: op = IrOp.And; break;
                case BinaryOperatorKind.ConditionalOr: op = IrOp.Or; break;
                default:
                    // Auch & und | ohne Kurzschluss: bewusst nicht zugelassen, damit die Auswertungsreihenfolge eindeutig bleibt.
                    Unsupported(binary.Syntax, "Operator " + binary.OperatorKind);
                    return null;
            }

            var left = Translate(binary.LeftOperand);
            var right = Translate(binary.RightOperand);
            if (left is null || right is null)
            {
                return null;
            }

            if (left.Type != right.Type)
            {
                Unsupported(binary.Syntax, "Operanden verschiedener Typen ohne explizite Erweiterung");
                return null;
            }

            switch (op)
            {
                case IrOp.Add:
                case IrOp.Sub:
                    if (left.Type == IrType.Bool || ContractBinder.MapType(binary.Type) != left.Type)
                    {
                        Unsupported(binary.Syntax, "Arithmetik ausserhalb von int und long");
                        return null;
                    }

                    return IrExpr.Binary(op, left.Type, binary.IsChecked, left, right);
                case IrOp.And:
                case IrOp.Or:
                    if (left.Type != IrType.Bool)
                    {
                        Unsupported(binary.Syntax, "Logik ausserhalb von bool");
                        return null;
                    }

                    return IrExpr.Binary(op, IrType.Bool, false, left, right);
                case IrOp.Eq:
                case IrOp.Ne:
                    return IrExpr.Binary(op, IrType.Bool, false, left, right);
                default:
                    if (left.Type == IrType.Bool)
                    {
                        Unsupported(binary.Syntax, "Groessenvergleich auf bool");
                        return null;
                    }

                    return IrExpr.Binary(op, IrType.Bool, false, left, right);
            }
        }

        private void Unsupported(SyntaxNode syntax, string what)
            => _report(Diagnostic.Create(SzDiagnostics.UnsupportedConstruct, syntax.GetLocation(), _rule, what));

        private static string Show(ITypeSymbol? type) => type?.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) ?? "?";

        private static string Describe(IOperation op)
        {
            var text = op.Syntax.ToString();
            return text.Length > 60 ? text.Substring(0, 57) + "..." : text;
        }
    }
}
