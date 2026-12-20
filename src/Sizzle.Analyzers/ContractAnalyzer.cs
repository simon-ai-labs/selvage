using System.Collections.Immutable;
using Sizzle.Frontend.Binding;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Sizzle.Analyzers
{
    /// <summary>
    /// Meldet Vertragskonstrukte ausserhalb der freigegebenen Sprache bereits beim Schreiben.
    /// Verwendet den Binder der CLI unveraendert; es gibt keine zweite Uebersetzung.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ContractAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
            SzDiagnostics.UnsupportedConstruct,
            SzDiagnostics.UnsupportedConversion,
            SzDiagnostics.Dynamic,
            SzDiagnostics.Capture,
            SzDiagnostics.IncompleteRule,
            SzDiagnostics.UnknownCall,
            SzDiagnostics.InvalidRuleId,
            SzDiagnostics.DuplicateRuleId,
            SzDiagnostics.UnsupportedTarget,
            SzDiagnostics.OverloadedOperator);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            // Je Datei melden, damit der Editor die Diagnose beim Tippen zeigt; Meldungen am Ende der
            // Uebersetzung erscheinen dort erst nach einem Build.
            context.RegisterCompilationStartAction(start =>
            {
                var bound = new System.Lazy<BindingResult>(() => ContractBinder.Bind(start.Compilation, start.CancellationToken));
                start.RegisterSemanticModelAction(model =>
                {
                    foreach (var diagnostic in bound.Value.Diagnostics)
                    {
                        if (diagnostic.Location.SourceTree == model.SemanticModel.SyntaxTree)
                        {
                            model.ReportDiagnostic(diagnostic);
                        }
                    }
                });
                start.RegisterCompilationEndAction(end =>
                {
                    foreach (var diagnostic in bound.Value.Diagnostics)
                    {
                        if (diagnostic.Location.SourceTree is null)
                        {
                            end.ReportDiagnostic(diagnostic);
                        }
                    }
                });
            });
        }
    }
}
