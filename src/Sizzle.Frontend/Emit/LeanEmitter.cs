using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using Sizzle.Frontend.Ir;

namespace Sizzle.Frontend.Emit
{
    /// <summary>
    /// Uebertraegt eine typgepruefte Regel in Lean-Daten (LS-17) und erzeugt den Huellsatz (LS-20).
    /// Die Ausgabe ist eine reine Funktion der Regel: voll qualifizierte Namen, feste Einrueckung,
    /// keine Zeitstempel. Ein fachlicher Name gelangt nie in Lean-Quelltext; Regel-IDs sind durch
    /// <see cref="SizzleRuleId"/> auf Grossbuchstaben und Ziffern beschraenkt.
    /// </summary>
    public static class LeanEmitter
    {
        public const string GeneratedNamespace = "SizzleGenerated";

        public static string HullTheorem(string ruleId) => GeneratedNamespace + "." + ruleId + ".required";

        /// <summary>Die Definition <c>contract</c> ohne umgebenden Namensraum.</summary>
        public static string Contract(IrRule rule)
        {
            var sb = new StringBuilder();
            sb.Append("def contract : Sizzle.Contract where\n");
            sb.Append("  params := [");
            for (var i = 0; i < rule.Target.Parameters.Count; i++)
            {
                sb.Append(i == 0 ? "" : ", ").Append(Ty(rule.Target.Parameters[i]));
            }

            sb.Append("]\n");
            sb.Append("  returns := ").Append(Ty(rule.Target.Returns)).Append('\n');
            sb.Append("  requires :=\n");
            Expr(sb, rule.Requires ?? IrExpr.Bool(true), 2);
            sb.Append('\n');
            sb.Append("  ensures :=\n");
            Expr(sb, rule.Ensures, 2);
            sb.Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// Huellsatz einer Vertragsregel. Der Solltyp entsteht hier aus den Vertragsdaten; das
        /// Kandidatenlemma <paramref name="proofTheorem"/> schliesst ihn nur bei gleichem Typ.
        /// </summary>
        public static string ContractHull(IrRule rule, string proofModule, string proofTheorem)
        {
            RequireLeanName(proofModule);
            RequireLeanName(proofTheorem);
            if (!SizzleRuleId.IsValid(rule.Id))
            {
                throw new ArgumentException("Ungueltige Regel-ID.", nameof(rule));
            }

            var sb = new StringBuilder();
            sb.Append("-- Erzeugt von Sizzle. Nicht bearbeiten und nicht einchecken.\n");
            sb.Append("import Extracted\nimport Sizzle.Binding\nimport ").Append(proofModule).Append("\n\n");
            sb.Append("namespace ").Append(GeneratedNamespace).Append('.').Append(rule.Id).Append("\n\n");
            sb.Append(Contract(rule)).Append('\n');
            sb.Append("theorem required : contract.Obligation Extracted.program 0 :=\n  ").Append(proofTheorem).Append("\n\n");
            sb.Append("end ").Append(GeneratedNamespace).Append('.').Append(rule.Id).Append('\n');
            return sb.ToString();
        }

        /// <summary>
        /// Huellsatz mit automatisch erzeugtem Beweis: der Solltyp entsteht wie in <see cref="ContractHull"/>
        /// aus den Vertragsdaten, den Beweis liefert <see cref="AutoProof"/>. Lean prueft beides.
        /// </summary>
        public static string AutoHull(IrRule rule, string proof, string preamble = "")
        {
            if (!SizzleRuleId.IsValid(rule.Id))
            {
                throw new ArgumentException("Ungueltige Regel-ID.", nameof(rule));
            }

            var sb = new StringBuilder();
            sb.Append("-- Erzeugt von Sizzle. Nicht bearbeiten und nicht einchecken.\n");
            sb.Append("import Extracted\nimport CIL.Verification\nimport CIL.Safety.SymbolicExecution\nimport CIL.Safety.LoopObligations\nimport Sizzle.Tactics\n\n");
            sb.Append("open CIL.Safety\nopen Sizzle\n\n");
            sb.Append("namespace ").Append(GeneratedNamespace).Append('.').Append(rule.Id).Append("\n\n");
            sb.Append(Contract(rule)).Append('\n');
            sb.Append(preamble);
            sb.Append("theorem required : contract.Obligation Extracted.program 0 := by\n").Append(proof).Append('\n');
            sb.Append("end ").Append(GeneratedNamespace).Append('.').Append(rule.Id).Append('\n');
            return sb.ToString();
        }

        /// <summary>Huellsatz einer benannten, im Katalog geschuetzten Sollaussage.</summary>
        public static string NamedHull(string ruleId, string statementModule, string statementDefinition, string proofModule, string proofTheorem)
        {
            RequireLeanName(statementModule);
            RequireLeanName(statementDefinition);
            RequireLeanName(proofModule);
            RequireLeanName(proofTheorem);
            if (!SizzleRuleId.IsValid(ruleId))
            {
                throw new ArgumentException("Ungueltige Regel-ID.", nameof(ruleId));
            }

            var sb = new StringBuilder();
            sb.Append("-- Erzeugt von Sizzle. Nicht bearbeiten und nicht einchecken.\n");
            sb.Append("import Extracted\nimport ").Append(statementModule).Append("\nimport ").Append(proofModule).Append("\n\n");
            sb.Append("namespace ").Append(GeneratedNamespace).Append('.').Append(ruleId).Append("\n\n");
            sb.Append("theorem required : ").Append(statementDefinition).Append(" Extracted.program 0 :=\n  ").Append(proofTheorem).Append("\n\n");
            sb.Append("end ").Append(GeneratedNamespace).Append('.').Append(ruleId).Append('\n');
            return sb.ToString();
        }

        public static bool IsLeanName(string? name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            var startOfPart = true;
            foreach (var c in name!)
            {
                if (c == '.')
                {
                    if (startOfPart)
                    {
                        return false;
                    }

                    startOfPart = true;
                    continue;
                }

                var letter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';
                var digit = c >= '0' && c <= '9';
                if (!(letter || (digit && !startOfPart)))
                {
                    return false;
                }

                startOfPart = false;
            }

            return !startOfPart;
        }

        private static void RequireLeanName(string name)
        {
            if (!IsLeanName(name))
            {
                throw new ArgumentException("Kein zulaessiger Lean-Name: " + name);
            }
        }

        private static string Ty(IrType type)
        {
            switch (type)
            {
                case IrType.Bool: return "Sizzle.Ty.bool";
                case IrType.Int32: return "Sizzle.Ty.int32";
                case IrType.Int64: return "Sizzle.Ty.int64";
                default: throw new ArgumentOutOfRangeException(nameof(type));
            }
        }

        private static void Expr(StringBuilder sb, IrExpr e, int depth)
        {
            sb.Append(' ', depth * 2);
            switch (e.Kind)
            {
                case IrKind.Const:
                    sb.Append("(Sizzle.Expr.const ").Append(Value(e)).Append(')');
                    return;
                case IrKind.Param:
                    sb.Append("(Sizzle.Expr.param ").Append(e.Index.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(' ').Append(Ty(e.Type)).Append(')');
                    return;
                case IrKind.Result:
                    sb.Append("(Sizzle.Expr.result ").Append(Ty(e.Type)).Append(')');
                    return;
                case IrKind.Unary:
                    sb.Append("(Sizzle.Expr.unary Sizzle.Op1.").Append(IrJsonWriter.OpName(e.Op)).Append(e.Checked ? " true" : " false").Append('\n');
                    break;
                case IrKind.Binary:
                    sb.Append("(Sizzle.Expr.binary Sizzle.Op2.").Append(IrJsonWriter.OpName(e.Op)).Append(e.Checked ? " true" : " false").Append('\n');
                    break;
                case IrKind.Cond:
                    sb.Append("(Sizzle.Expr.cond\n");
                    break;
                case IrKind.Widen:
                    sb.Append("(Sizzle.Expr.widen\n");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(e));
            }

            for (var i = 0; i < e.Children.Count; i++)
            {
                Expr(sb, e.Children[i], depth + 1);
                sb.Append(i == e.Children.Count - 1 ? ")" : "\n");
            }
        }

        private static string Value(IrExpr e)
        {
            if (e.Type == IrType.Bool)
            {
                return e.Value == "true" ? "(Sizzle.Val.bool true)" : "(Sizzle.Val.bool false)";
            }

            if (!IrConstants.IsValid(e.Type, e.Value))
            {
                throw new ArgumentException("Konstante ausserhalb des Wertebereichs: " + e.Value);
            }

            var number = BigInteger.Parse(e.Value!, System.Globalization.CultureInfo.InvariantCulture);
            // Literale in der Breite des Typs: nicht negative direkt, negative als Negation.
            var ctor = e.Type == IrType.Int32 ? "int32" : "int64";
            var literal = number.Sign < 0
                ? "(-" + BigInteger.Negate(number).ToString(System.Globalization.CultureInfo.InvariantCulture) + ")"
                : number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "(Sizzle.Val." + ctor + " " + literal + ")";
        }
    }
}
