using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Selvage.CodeFixes
{
    /// <summary>
    /// Offers the one correction a contract error has. The binder says in the property <c>fix</c> of the diagnostic which case it is; a message is never read.
    /// No correction adds or changes a precondition, or removes a clause or <c>[Verify]</c>: that would make the rule say less (ADR-46).
    /// Every correction is a list of changes to the text, so everything around it stays as the user wrote it.
    /// </summary>
    public abstract class ContractFix : CodeFixProvider
    {
        private const string Kind = "fix";

        /// <summary>The changes for one diagnostic. Empty where the place turns out not to have one obvious correction.</summary>
        protected abstract IEnumerable<TextChange> Changes(string kind, SyntaxNode node, SemanticModel model, SourceText text, CancellationToken cancellationToken);

        /// <summary>What the light bulb shows.</summary>
        protected abstract string Title(string kind);

        public sealed override async Task RegisterCodeFixesAsync(CodeFixContext context)
        {
            foreach (var diagnostic in context.Diagnostics)
            {
                if (diagnostic.Properties.TryGetValue(Kind, out var kind) && kind != null
                    && await ApplyAsync(context.Document, kind, ImmutableArray.Create(diagnostic), context.CancellationToken).ConfigureAwait(false) is { } changed)
                {
                    context.RegisterCodeFix(CodeAction.Create(Title(kind), _ => Task.FromResult(changed), kind), diagnostic);
                }
            }
        }

        /// <summary>The document with the corrections of one kind, or null if there is nothing to correct.</summary>
        protected async Task<Document?> ApplyAsync(Document document, string kind, ImmutableArray<Diagnostic> diagnostics, CancellationToken cancellationToken)
        {
            var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
            var model = await document.GetSemanticModelAsync(cancellationToken).ConfigureAwait(false);
            if (root is null || model is null)
            {
                return null;
            }

            var text = await document.GetTextAsync(cancellationToken).ConfigureAwait(false);
            // Two clauses of one method ask for the same attribute.
            var changes = diagnostics.Where(d => d.Properties.TryGetValue(Kind, out var k) && k == kind)
                .SelectMany(d => Changes(kind, root.FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true), model, text, cancellationToken))
                .Distinct().OrderBy(c => c.Span.Start).ToList();
            return changes.Count == 0 ? null : document.WithText(text.WithChanges(changes));
        }
    }

    /// <summary>Corrections that cannot be wrong: <c>dotnet format analyzers</c> applies them everywhere.</summary>
    [ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(CertainContractFix)), Shared]
    public sealed class CertainContractFix : ContractFix
    {
        public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create("SEL1005", "SEL1006", "SEL1013");

        public override FixAllProvider GetFixAllProvider()
            => FixAllProvider.Create((context, document, diagnostics) => ApplyAsync(document, context.CodeActionEquivalenceKey ?? "", diagnostics, context.CancellationToken));

        protected override string Title(string kind) => kind == "verify" ? "Add [Verify]" : kind == "result-type" ? "Write the return type of the method" : "Name the return value as in the first Spec.Ensures";

        protected override IEnumerable<TextChange> Changes(string kind, SyntaxNode node, SemanticModel model, SourceText text, CancellationToken cancellationToken)
            => kind == "verify" ? Verify(node, model, text) : kind == "result-type" ? ResultType(node, model, cancellationToken) : ResultName(node, model, cancellationToken);

        private static IEnumerable<TextChange> Verify(SyntaxNode node, SemanticModel model, SourceText text)
        {
            var start = node.Ancestors().First(a => a is MemberDeclarationSyntax || a is AccessorDeclarationSyntax).GetFirstToken().SpanStart;
            // The class Verify of the contracts is no attribute, so only the full name of the attribute decides.
            var found = model.LookupNamespacesAndTypes(start, name: "VerifyAttribute");
            var attribute = found.Length == 1 && found[0].ToDisplayString() == "Selvage.VerifyAttribute" ? "[Verify]" : "[global::Selvage.Verify]";
            var line = text.Lines.GetLineFromPosition(start);
            var before = text.ToString(TextSpan.FromBounds(line.Start, start));
            yield return new TextChange(new TextSpan(start, 0), attribute
                + (string.IsNullOrWhiteSpace(before) ? text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak)) + before : " "));
        }

        private static IEnumerable<TextChange> ResultType(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
        {
            if (Method(node, model, cancellationToken) is { } method && node.FirstAncestorOrSelf<ParameterSyntax>()?.Type is { } type)
            {
                yield return new TextChange(type.Span, method.ReturnType.ToMinimalDisplayString(model, type.SpanStart));
            }
        }

        private static IEnumerable<TextChange> ResultName(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
        {
            // The name of the first clause that has one; the binder reports only a clause behind it.
            var clause = node.FirstAncestorOrSelf<InvocationExpressionSyntax>();
            var clauses = clause?.FirstAncestorOrSelf<BlockSyntax>()?.Statements.OfType<ExpressionStatementSyntax>()
                .Select(s => s.Expression).OfType<InvocationExpressionSyntax>().Where(c => model.GetSymbolInfo(c, cancellationToken).Symbol?.Name == "Ensures").ToList();
            if (clauses is null || Named(clauses[0]) is not { } first || Named(clause!) is not { } own)
            {
                return Array.Empty<TextChange>();
            }

            var symbol = model.GetDeclaredSymbol(own, cancellationToken);
            var names = clause!.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).ToList();
            // A word of that name behind a dot is a member and means the same afterwards. Any other one means something else.
            if (names.Any(t => t.ValueText == first.Identifier.ValueText && !(t.Parent?.Parent is MemberAccessExpressionSyntax access && access.Name == t.Parent)))
            {
                return Array.Empty<TextChange>();
            }

            return names.Where(t => t == own.Identifier || (t.Parent is IdentifierNameSyntax name && SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(name, cancellationToken).Symbol, symbol)))
                .Select(t => new TextChange(t.Span, first.Identifier.Text));
        }

        private static ParameterSyntax? Named(InvocationExpressionSyntax clause)
            => clause.ArgumentList.Arguments[0].Expression switch
            {
                ParenthesizedLambdaExpressionSyntax { ParameterList: { Parameters: { Count: 1 } } } wide => wide.ParameterList.Parameters[0],
                SimpleLambdaExpressionSyntax simple => simple.Parameter,
                _ => null,
            };

        private static IMethodSymbol? Method(SyntaxNode node, SemanticModel model, CancellationToken cancellationToken)
            => node.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax || a is AccessorDeclarationSyntax) is { } member ? model.GetDeclaredSymbol(member, cancellationToken) as IMethodSymbol : null;
    }

    /// <summary>Corrections a person decides about at each place: they change who may call the method, or to which paths a clause applies. There is no "fix all".</summary>
    [ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(SingleContractFix)), Shared]
    public sealed class SingleContractFix : ContractFix
    {
        public override ImmutableArray<string> FixableDiagnosticIds { get; } = ImmutableArray.Create("SEL1009", "SEL1012");

        public override FixAllProvider? GetFixAllProvider() => null;

        protected override string Title(string kind) => kind == "visible" ? "Make the method internal" : "Move the clause to the start of the method";

        protected override IEnumerable<TextChange> Changes(string kind, SyntaxNode node, SemanticModel model, SourceText text, CancellationToken cancellationToken)
            => kind == "visible" ? Visible(node) : ToTheStart(node, model, text, cancellationToken);

        private static IEnumerable<TextChange> Visible(SyntaxNode node)
        {
            if (node.FirstAncestorOrSelf<MethodDeclarationSyntax>() is { } method)
            {
                var written = method.Modifiers.FirstOrDefault(m => m.IsKind(SyntaxKind.PrivateKeyword));
                yield return written.IsKind(SyntaxKind.PrivateKeyword)
                    ? new TextChange(written.Span, "internal")
                    : new TextChange(new TextSpan(method.Modifiers[0].SpanStart, 0), "internal ");
            }
        }

        private static IEnumerable<TextChange> ToTheStart(SyntaxNode node, SemanticModel model, SourceText text, CancellationToken cancellationToken)
        {
            if (!(node.FirstAncestorOrSelf<ExpressionStatementSyntax>() is { Expression: InvocationExpressionSyntax clause, Parent: BlockSyntax { Parent: MemberDeclarationSyntax or AccessorDeclarationSyntax } body } statement)
                || statement.ContainsDirectives || !ReadsOnlyFixedParameters(clause, body, model, cancellationToken))
            {
                yield break;
            }

            // Behind the clauses that already stand at the start. A constant or a local function between them stays where it is.
            StatementSyntax? last = null;
            foreach (var other in body.Statements)
            {
                if (other is ExpressionStatementSyntax { Expression: InvocationExpressionSyntax call } && IsSpec(model.GetSymbolInfo(call, cancellationToken).Symbol))
                {
                    last = other;
                }
                else if (!(other is LocalDeclarationStatementSyntax { IsConst: true } || other is LocalFunctionStatementSyntax || other is EmptyStatementSyntax))
                {
                    break;
                }
            }

            // Its comments move with it, the empty lines above it do not.
            var start = statement.FullSpan.Start;
            for (var line = text.Lines.GetLineFromPosition(start); start == line.Start && line.End < statement.SpanStart && string.IsNullOrWhiteSpace(line.ToString()); line = text.Lines.GetLineFromPosition(start))
            {
                start = line.EndIncludingLineBreak;
            }

            var moved = TextSpan.FromBounds(start, statement.FullSpan.End);
            yield return new TextChange(new TextSpan(last?.FullSpan.End ?? body.Statements[0].FullSpan.Start, 0), text.ToString(moved));
            // No two empty lines where there was one above and one below.
            var below = text.Lines.GetLineFromPosition(moved.End);
            yield return new TextChange(below.Start == moved.End && string.IsNullOrWhiteSpace(below.ToString()) ? statement.FullSpan : moved, "");
        }

        /// <summary>
        /// Whether the clause means the same at the start of the method: it reads its own parameters, constants and those parameters of the method that are never assigned.
        /// What a member of an object holds may be another value there, so it is not moved.
        /// </summary>
        private static bool ReadsOnlyFixedParameters(InvocationExpressionSyntax clause, BlockSyntax body, SemanticModel model, CancellationToken cancellationToken)
        {
            var flow = model.AnalyzeDataFlow(body);
            foreach (var node in clause.ArgumentList.DescendantNodes())
            {
                if (node is ThisExpressionSyntax || node is BaseExpressionSyntax || node is ElementAccessExpressionSyntax)
                {
                    return false;
                }

                if (!(node is SimpleNameSyntax name))
                {
                    continue;
                }

                switch (model.GetSymbolInfo(name, cancellationToken).Symbol)
                {
                    case INamespaceOrTypeSymbol _:
                    case IFieldSymbol { IsConst: true }:
                    case IMethodSymbol { IsStatic: true }:
                    case IParameterSymbol own when own.DeclaringSyntaxReferences.Any(r => clause.Span.Contains(r.Span)):
                    case IParameterSymbol { RefKind: RefKind.None } parameter when !flow!.WrittenInside.Contains(parameter) && !flow.UnsafeAddressTaken.Contains(parameter):
                        break;
                    default:
                        return false;
                }
            }

            return true;
        }

        private static bool IsSpec(ISymbol? symbol) => symbol?.ContainingType?.ToDisplayString() == "Selvage.Spec";
    }
}
