using System.Collections.Generic;

namespace Sizzle.Frontend.Ir
{
    /// <summary>
    /// Typregeln der Vertragsdarstellung (spec/contract-ir-v1.md, Abschnitt 3).
    /// Wird nach dem Binden und nach jedem Dekodieren fremder Daten ausgefuehrt:
    /// falsche Indizes und Typen werden abgelehnt, bevor ein Auswerter sie sieht.
    /// </summary>
    public static class IrTypeChecker
    {
        public static IReadOnlyList<string> Check(IrRule rule)
        {
            var errors = new List<string>();
            if (!SizzleRuleId.IsValid(rule.Id))
            {
                errors.Add("Regel-ID '" + rule.Id + "' ist ungueltig.");
            }

            if (rule.Requires != null)
            {
                Check(rule.Requires, rule.Target, false, "requires", errors);
                if (rule.Requires.Type != IrType.Bool)
                {
                    errors.Add("requires: Vorbedingung muss Bool sein.");
                }
            }

            Check(rule.Ensures, rule.Target, true, "ensures", errors);
            if (rule.Ensures.Type != IrType.Bool)
            {
                errors.Add("ensures: Nachbedingung muss Bool sein.");
            }

            return errors;
        }

        private static void Check(IrExpr e, IrTarget target, bool resultAllowed, string path, List<string> errors)
        {
            for (var i = 0; i < e.Children.Count; i++)
            {
                Check(e.Children[i], target, resultAllowed, path + "/" + i, errors);
            }

            switch (e.Kind)
            {
                case IrKind.Const:
                    if (!IrConstants.IsValid(e.Type, e.Value))
                    {
                        errors.Add(path + ": Konstante '" + e.Value + "' passt nicht zu " + e.Type + ".");
                    }

                    break;
                case IrKind.Param:
                    if (e.Index < 0 || e.Index >= target.Parameters.Count)
                    {
                        errors.Add(path + ": Parameterindex " + e.Index + " liegt ausserhalb der Signatur.");
                    }
                    else if (target.Parameters[e.Index] != e.Type)
                    {
                        errors.Add(path + ": Parameter " + e.Index + " hat Typ " + target.Parameters[e.Index] + ", nicht " + e.Type + ".");
                    }

                    break;
                case IrKind.Result:
                    if (!resultAllowed)
                    {
                        errors.Add(path + ": Das Ergebnis ist in der Vorbedingung nicht verfuegbar.");
                    }
                    else if (target.Returns != e.Type)
                    {
                        errors.Add(path + ": Ergebnis hat Typ " + target.Returns + ", nicht " + e.Type + ".");
                    }

                    break;
                case IrKind.Unary:
                    if (e.Children.Count != 1)
                    {
                        errors.Add(path + ": unary braucht genau einen Operanden.");
                    }
                    else if (e.Op == IrOp.Not)
                    {
                        Require(e.Type == IrType.Bool && e.Children[0].Type == IrType.Bool && !e.Checked, path, "not erwartet Bool ohne Ueberlaufmodus.", errors);
                    }
                    else if (e.Op == IrOp.Neg)
                    {
                        Require(IsInt(e.Type) && e.Children[0].Type == e.Type, path, "neg erwartet einen Ganzzahloperanden desselben Typs.", errors);
                    }
                    else
                    {
                        errors.Add(path + ": Operator " + e.Op + " ist nicht unaer.");
                    }

                    break;
                case IrKind.Binary:
                    if (e.Children.Count != 2)
                    {
                        errors.Add(path + ": binary braucht genau zwei Operanden.");
                        break;
                    }

                    var l = e.Children[0].Type;
                    var r = e.Children[1].Type;
                    switch (e.Op)
                    {
                        case IrOp.Add:
                        case IrOp.Sub:
                            Require(IsInt(e.Type) && l == e.Type && r == e.Type, path, e.Op + " erwartet zwei Ganzzahlen des Ergebnistyps.", errors);
                            break;
                        case IrOp.Lt:
                        case IrOp.Le:
                        case IrOp.Gt:
                        case IrOp.Ge:
                            Require(e.Type == IrType.Bool && IsInt(l) && l == r && !e.Checked, path, e.Op + " erwartet zwei Ganzzahlen gleicher Breite.", errors);
                            break;
                        case IrOp.Eq:
                        case IrOp.Ne:
                            Require(e.Type == IrType.Bool && l == r && !e.Checked, path, e.Op + " erwartet zwei Operanden gleichen Typs.", errors);
                            break;
                        case IrOp.And:
                        case IrOp.Or:
                            Require(e.Type == IrType.Bool && l == IrType.Bool && r == IrType.Bool && !e.Checked, path, e.Op + " erwartet zwei Bool-Operanden.", errors);
                            break;
                        default:
                            errors.Add(path + ": Operator " + e.Op + " ist nicht binaer.");
                            break;
                    }

                    break;
                case IrKind.Cond:
                    if (e.Children.Count != 3)
                    {
                        errors.Add(path + ": cond braucht genau drei Operanden.");
                    }
                    else
                    {
                        Require(e.Children[0].Type == IrType.Bool && e.Children[1].Type == e.Type && e.Children[2].Type == e.Type, path, "cond erwartet Bool und zwei Zweige des Ergebnistyps.", errors);
                    }

                    break;
                case IrKind.Widen:
                    Require(e.Children.Count == 1 && e.Type == IrType.Int64 && e.Children[0].Type == IrType.Int32, path, "widen erweitert genau Int32 nach Int64.", errors);
                    break;
                default:
                    errors.Add(path + ": unbekannter Knoten.");
                    break;
            }
        }

        private static bool IsInt(IrType t) => t == IrType.Int32 || t == IrType.Int64;

        private static void Require(bool ok, string path, string message, List<string> errors)
        {
            if (!ok)
            {
                errors.Add(path + ": " + message);
            }
        }
    }

    /// <summary>Kopie der ID-Regel aus Sizzle.Contracts, damit das Frontend ohne diese Referenz auskommt.</summary>
    public static class SizzleRuleId
    {
        public static bool IsValid(string? id)
        {
            if (id is null || id.Length == 0 || id.Length > 16 || id[0] < 'A' || id[0] > 'Z')
            {
                return false;
            }

            foreach (var c in id)
            {
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')))
                {
                    return false;
                }
            }

            return true;
        }
    }

    public static class IrConstants
    {
        public static bool IsValid(IrType type, string? value)
        {
            if (value is null)
            {
                return false;
            }

            if (type == IrType.Bool)
            {
                return value == "true" || value == "false";
            }

            if (!System.Numerics.BigInteger.TryParse(value, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var n))
            {
                return false;
            }

            // Kanonische Form: keine fuehrenden Nullen, kein Pluszeichen, kein "-0".
            if (n.ToString(System.Globalization.CultureInfo.InvariantCulture) != value)
            {
                return false;
            }

            return type == IrType.Int32
                ? n >= int.MinValue && n <= int.MaxValue
                : n >= long.MinValue && n <= long.MaxValue;
        }
    }
}
