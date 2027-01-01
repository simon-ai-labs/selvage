using System.Reflection;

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

        /// <summary>The version of this DLL, tool or analyzer. It stands before the descriptors, because they are made with it.</summary>
        private static readonly string? Version =
            typeof(SelDiagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        /// <summary>It stands before the descriptors, because each of them enters itself here.</summary>
        private static readonly List<DiagnosticDescriptor> Made = new List<DiagnosticDescriptor>();

        private static DiagnosticDescriptor D(string id, string title, string message)
        {
            var made = new DiagnosticDescriptor(id, title, message, Category, DiagnosticSeverity.Error, true, helpLinkUri: HelpLink(id));
            Made.Add(made);
            return made;
        }

        /// <summary>Where the page of the diagnostics explains this code, as it was when this version was released.</summary>
        public static string HelpLink(string code) => HelpLink(code, Version);

        /// <summary>
        /// The same for a given version. Every release has the tag v&lt;version&gt;; a version in development has none and
        /// takes the main branch. Installed packages link to this page and its anchors, so neither may be renamed.
        /// </summary>
        public static string HelpLink(string code, string? version)
        {
            // What follows the plus is the commit the DLL was built from.
            var released = version?.Split('+')[0];
            var state = released is null || released.Contains("-dev") ? "main" : "v" + released;
            return "https://github.com/simon-ai-labs/selvage/blob/" + state + "/docs/diagnostics.md#" + code.ToLowerInvariant();
        }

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
            "Rule {0}: call to '{1}' is not allowed in a contract");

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

        public static readonly DiagnosticDescriptor ClassRule = D("SEL1018", "Rule of a class that cannot be used",
            "The rule of the class {0}: {1}");

        /// <summary>Every diagnostic of the binder. It stands after the descriptors, because fields are set in the order of the text.</summary>
        public static readonly ImmutableArray<DiagnosticDescriptor> All = Made.ToImmutableArray();

        private static string Names => string.Join(", ", Ir.IrExceptions.Known.Select(n => n.Substring("System.".Length)));
    }
}
