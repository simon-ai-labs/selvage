using System.Collections.Immutable;
using Sizzle.Frontend.Binding;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Sizzle.Analyzers
{
    /// <summary>
    /// Reports contract constructs outside the approved language already while writing.
    /// Uses the CLI's binder unchanged; there is no second translation.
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
            SzDiagnostics.OverloadedOperator,
            SzDiagnostics.MisplacedClause,
            SzDiagnostics.OrphanedClause);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            // Report per file so that the editor shows the diagnostic while typing; diagnostics at the end of the
            // compilation only appear there after a build.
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
