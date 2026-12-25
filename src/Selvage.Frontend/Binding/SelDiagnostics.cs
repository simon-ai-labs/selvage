namespace Selvage.Frontend.Binding
{
    /// <summary>
    /// Diagnostic catalog of contract binding. Analyzer and CLI use the same descriptors,
    /// so that editor and checker report the same code at the same source location.
    /// SEL1xxx means Unsupported: a construct lies outside the approved profile.
    /// </summary>
    public static class SelDiagnostics
    {
        private const string Category = "Selvage";
        private const string Help = "https://github.com/simon-ai-labs/selvage/blob/main/docs/diagnostics.md#";

        private static DiagnosticDescriptor D(string id, string title, string message)
            => new DiagnosticDescriptor(id, title, message, Category, DiagnosticSeverity.Error, true, helpLinkUri: Help + id.ToLowerInvariant());

        public static readonly DiagnosticDescriptor UnsupportedConstruct = D("SEL1001", "Unsupported construct in contract",
            "Rule {0}: '{1}' is outside the approved contract language");

        public static readonly DiagnosticDescriptor UnsupportedConversion = D("SEL1006", "Unsupported conversion in contract",
            "Rule {0}: {1} conversion from {2} to {3} is not allowed in the first profile");

        public static readonly DiagnosticDescriptor Dynamic = D("SEL1011", "dynamic in contract",
            "Rule {0}: dynamically bound expressions are not allowed");

        public static readonly DiagnosticDescriptor Capture = D("SEL1004", "Access to data outside the contract",
            "Rule {0}: '{1}' is neither a parameter nor a constant; captures and mutable data are not allowed");

        public static readonly DiagnosticDescriptor IncompleteRule = D("SEL1005", "Incomplete rule",
            "Rule {0}: {1}");

        public static readonly DiagnosticDescriptor UnknownCall = D("SEL1002", "Unknown call in contract",
            "Rule {0}: call to '{1}' is not allowed; contracts must not call methods");

        public static readonly DiagnosticDescriptor InvalidRuleId = D("SEL1007", "Invalid rule ID",
            "The rule ID must be a string literal of the form [A-Z][A-Z0-9]{{0,15}}{0}");

        public static readonly DiagnosticDescriptor DuplicateRuleId = D("SEL1008", "Duplicate rule ID",
            "The rule ID {0} is assigned more than once in this contract project");

        public static readonly DiagnosticDescriptor UnsupportedTarget = D("SEL1009", "Target method outside the profile",
            "Rule {0}: {1}");

        public static readonly DiagnosticDescriptor OverloadedOperator = D("SEL1010", "Overloaded operator in contract",
            "Rule {0}: the user-defined operator '{1}' is not allowed{2}");

        public static readonly DiagnosticDescriptor MisplacedClause = D("SEL1012", "Clause outside the contract block",
            "Rule {0}: Spec.{1} must be a statement of its own at the start of {2}");

        public static readonly DiagnosticDescriptor OrphanedClause = D("SEL1013", "Clause without [Verify]",
            "Spec.{0} has no effect in '{1}': only a method marked with [Verify] is proven");

        public static readonly DiagnosticDescriptor InvalidInitialState = D("SEL1014", "Initial state outside Spec.State",
            "Rule {0}: the initial state {1} does not satisfy Spec.State; the proof would say nothing about the state every sequence starts in");

        public static readonly DiagnosticDescriptor StepLeavesStates = D("SEL1015", "Step into a state outside Spec.State",
            "Rule {0}: Spec.Step leads from state {1} with action {2} to state {3}, which Spec.State excludes; the proof would say nothing about what happens there");

        public static readonly DiagnosticDescriptor UnknownException = D("SEL1016", "Exception outside the profile",
            "Rule {0}: Spec.Throws cannot name '{1}'; it can name " + Names);

        public static readonly DiagnosticDescriptor MisplacedChain = D("SEL1017", "Verify.For outside a contract project",
            "Verify.For has no effect here: the rules of this project are the methods marked with [Verify]. Write the rule in the method, with [Verify] and Spec.Ensures; "
            + "a rule written with Verify.For is never proven, in no project");

        private static string Names => string.Join(", ", Ir.IrExceptions.Known.Select(n => n.Substring("System.".Length)));
    }
}
