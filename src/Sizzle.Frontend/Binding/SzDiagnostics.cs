using Microsoft.CodeAnalysis;

namespace Sizzle.Frontend.Binding
{
    /// <summary>
    /// Diagnosekatalog der Vertragsbindung. Analyzer und CLI verwenden dieselben Deskriptoren,
    /// damit Editor und Pruefer dieselbe Kennung am selben Quellort melden.
    /// SIZ1xxx bedeutet Unsupported: ein Konstrukt liegt ausserhalb des freigegebenen Profils.
    /// </summary>
    public static class SzDiagnostics
    {
        private const string Category = "Sizzle";
        private const string Help = "https://github.com/simon-ai-labs/sizzle/blob/main/docs/diagnostics.md#";

        private static DiagnosticDescriptor D(string id, string title, string message)
            => new DiagnosticDescriptor(id, title, message, Category, DiagnosticSeverity.Error, true, helpLinkUri: Help + id.ToLowerInvariant());

        public static readonly DiagnosticDescriptor UnsupportedConstruct = D("SIZ1001", "Nicht unterstuetztes Konstrukt im Vertrag",
            "Regel {0}: '{1}' liegt ausserhalb der freigegebenen Vertragssprache");

        public static readonly DiagnosticDescriptor UnsupportedConversion = D("SIZ1006", "Nicht unterstuetzte Konversion im Vertrag",
            "Regel {0}: {1} Konversion von {2} nach {3} ist im ersten Profil nicht zugelassen");

        public static readonly DiagnosticDescriptor Dynamic = D("SIZ1011", "dynamic im Vertrag",
            "Regel {0}: dynamisch gebundene Ausdruecke sind nicht zugelassen");

        public static readonly DiagnosticDescriptor Capture = D("SIZ1004", "Zugriff auf Daten ausserhalb des Vertrags",
            "Regel {0}: '{1}' ist weder Parameter noch Konstante; Captures und veraenderliche Daten sind nicht zugelassen");

        public static readonly DiagnosticDescriptor IncompleteRule = D("SIZ1005", "Unvollstaendige Regel",
            "Regel {0}: {1}");

        public static readonly DiagnosticDescriptor UnknownCall = D("SIZ1002", "Unbekannter Aufruf im Vertrag",
            "Regel {0}: Aufruf von '{1}' ist nicht zugelassen; Vertraege duerfen keine Methoden aufrufen");

        public static readonly DiagnosticDescriptor InvalidRuleId = D("SIZ1007", "Ungueltige Regel-ID",
            "Die Regel-ID muss ein Zeichenkettenliteral der Form [A-Z][A-Z0-9]{{0,15}} sein{0}");

        public static readonly DiagnosticDescriptor DuplicateRuleId = D("SIZ1008", "Doppelte Regel-ID",
            "Die Regel-ID {0} ist in diesem Vertragsprojekt mehrfach vergeben");

        public static readonly DiagnosticDescriptor UnsupportedTarget = D("SIZ1009", "Zielmethode ausserhalb des Profils",
            "Regel {0}: {1}");

        public static readonly DiagnosticDescriptor OverloadedOperator = D("SIZ1010", "Ueberladener Operator im Vertrag",
            "Regel {0}: der benutzerdefinierte Operator '{1}' ist nicht zugelassen");
    }
}
