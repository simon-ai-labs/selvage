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
            context.RegisterCompilationAction(compilationContext =>
            {
                var result = ContractBinder.Bind(compilationContext.Compilation, compilationContext.CancellationToken);
                foreach (var diagnostic in result.Diagnostics)
                {
                    compilationContext.ReportDiagnostic(diagnostic);
                }
            });
        }
    }
}
