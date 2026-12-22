using Microsoft.CodeAnalysis;

namespace Sizzle.Frontend.Binding
{
    /// <summary>
    /// Diagnostic catalog of contract binding. Analyzer and CLI use the same descriptors,
    /// so that editor and checker report the same code at the same source location.
    /// SIZ1xxx means Unsupported: a construct lies outside the approved profile.
    /// </summary>
    public static class SzDiagnostics
    {
        private const string Category = "Sizzle";
        private const string Help = "https://github.com/simon-ai-labs/sizzle/blob/main/docs/diagnostics.md#";

        private static DiagnosticDescriptor D(string id, string title, string message)
            => new DiagnosticDescriptor(id, title, message, Category, DiagnosticSeverity.Error, true, helpLinkUri: Help + id.ToLowerInvariant());

        public static readonly DiagnosticDescriptor UnsupportedConstruct = D("SIZ1001", "Unsupported construct in contract",
            "Rule {0}: '{1}' is outside the approved contract language");

        public static readonly DiagnosticDescriptor UnsupportedConversion = D("SIZ1006", "Unsupported conversion in contract",
            "Rule {0}: {1} conversion from {2} to {3} is not allowed in the first profile");

        public static readonly DiagnosticDescriptor Dynamic = D("SIZ1011", "dynamic in contract",
            "Rule {0}: dynamically bound expressions are not allowed");

        public static readonly DiagnosticDescriptor Capture = D("SIZ1004", "Access to data outside the contract",
            "Rule {0}: '{1}' is neither a parameter nor a constant; captures and mutable data are not allowed");

        public static readonly DiagnosticDescriptor IncompleteRule = D("SIZ1005", "Incomplete rule",
            "Rule {0}: {1}");

        public static readonly DiagnosticDescriptor UnknownCall = D("SIZ1002", "Unknown call in contract",
            "Rule {0}: call to '{1}' is not allowed; contracts must not call methods");

        public static readonly DiagnosticDescriptor InvalidRuleId = D("SIZ1007", "Invalid rule ID",
            "The rule ID must be a string literal of the form [A-Z][A-Z0-9]{{0,15}}{0}");

        public static readonly DiagnosticDescriptor DuplicateRuleId = D("SIZ1008", "Duplicate rule ID",
            "The rule ID {0} is assigned more than once in this contract project");

        public static readonly DiagnosticDescriptor UnsupportedTarget = D("SIZ1009", "Target method outside the profile",
            "Rule {0}: {1}");

        public static readonly DiagnosticDescriptor OverloadedOperator = D("SIZ1010", "Overloaded operator in contract",
            "Rule {0}: the user-defined operator '{1}' is not allowed");

        public static readonly DiagnosticDescriptor MisplacedClause = D("SIZ1012", "Clause outside the contract block",
            "Rule {0}: Spec.{1} must be a statement of its own at the start of the method body; here it would silently hold for every call");

        public static readonly DiagnosticDescriptor OrphanedClause = D("SIZ1013", "Clause without [Verify]",
            "Spec.{0} has no effect in '{1}': only a method marked with [Verify] is proven");
    }
}
