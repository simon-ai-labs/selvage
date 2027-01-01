namespace Selvage.Analyzers
{
    /// <summary>
    /// Reports contract constructs outside the approved language already while writing.
    /// Uses the CLI's binder unchanged; there is no second translation.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ContractAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => SelDiagnostics.All;

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            // Report per file so that the editor shows the diagnostic while typing; diagnostics at the end of the
            // compilation only appear there after a build.
            context.RegisterCompilationStartAction(start =>
            {
                var bound = new System.Lazy<BindingResult>(() => ContractBinder.Bind(start.Compilation, start.CancellationToken, floatingPoint: true));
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
