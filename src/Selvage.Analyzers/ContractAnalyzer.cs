using System.Collections.Immutable;
using System.Linq;
using Selvage.Frontend.Binding;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Selvage.Analyzers
{
    /// <summary>
    /// Reports contract constructs outside the approved language already while writing.
    /// Uses the CLI's binder unchanged; there is no second translation.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ContractAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(
            SelDiagnostics.UnsupportedConstruct,
            SelDiagnostics.UnsupportedConversion,
            SelDiagnostics.Dynamic,
            SelDiagnostics.Capture,
            SelDiagnostics.IncompleteRule,
            SelDiagnostics.UnknownCall,
            SelDiagnostics.InvalidRuleId,
            SelDiagnostics.DuplicateRuleId,
            SelDiagnostics.UnsupportedTarget,
            SelDiagnostics.OverloadedOperator,
            SelDiagnostics.MisplacedClause,
            SelDiagnostics.OrphanedClause,
            SelDiagnostics.InvalidInitialState,
            SelDiagnostics.StepLeavesStates,
            SelDiagnostics.UnknownException);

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
                        // What the compiler reports itself is already in the editor and in the build.
                        if (SupportedDiagnostics.Any(d => d.Id == diagnostic.Id) && diagnostic.Location.SourceTree == model.SemanticModel.SyntaxTree)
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
