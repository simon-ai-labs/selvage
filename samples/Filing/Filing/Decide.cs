using Sizzle.Contracts;

namespace Filing;

/// <summary>
/// Entscheidungskern fuer Freigabe und Versand. Eine reine Funktion ueber zwei Ganzzahlen:
/// <code>
/// state  = v + 2 * a + 4 * p     v: 0 = Version 1, 1 = Version 2
///                                a: 1 = B hat die aktuelle Version freigegeben
///                                p: 0 = offen, 1 = versandt, 2 = storniert
/// action = 0..5                  approve_A, approve_B, edit, cancel, send, send_other
/// output = nextState + 16 * emittedVersion     emittedVersion 0 = keine Versandabsicht
/// Fehlerwert = -1
/// </code>
/// Die Kodierungen 4 und 5 (versandt ohne Freigabe) sind ungueltig. Jede ungueltige Eingabe
/// ergibt -1; sie wird nie stillschweigend als gueltiger Zustand behandelt. Der Aufrufer prueft
/// den Fehlerwert, bevor er die Ausgabe dekodiert.
/// </summary>
public static class Core
{
    public const int Error = -1;

    [Rule("F01", Title = "Version: ausgegebene, genehmigte und aktuelle Revision stimmen ueberein", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F01", Proof = "FilingCil.Decide.f01", Level = "CilRefinement")]
    [Example(2, 2, Returns = 1, Rule = "F01", Note = "Aenderung hebt die Freigabe auf")]
    [Example(2, 4, Returns = 22, Rule = "F01", Note = "Versand der freigegebenen Version 1")]
    [Example(3, 4, Returns = 39, Rule = "F01", Note = "Versand der freigegebenen Version 2")]
    [Rule("F02", Title = "Freigabe: Versandabsicht nur nach Freigabe durch B", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F02", Proof = "FilingCil.Decide.f02", Level = "CilRefinement")]
    [Example(0, 0, Returns = 0, Rule = "F02", Note = "Selbstfreigabe durch A hat keine Wirkung")]
    [Example(0, 1, Returns = 2, Rule = "F02", Note = "Freigabe durch B")]
    [Example(0, 4, Returns = 0, Rule = "F02", Note = "kein Versand ohne Freigabe")]
    [Rule("F03", Title = "Mandant: send_other erzeugt keine Versandabsicht", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F03", Proof = "FilingCil.Decide.f03", Level = "CilRefinement")]
    [Example(2, 5, Returns = 2, Rule = "F03", Note = "fremder Mandant, Version 1")]
    [Example(3, 5, Returns = 3, Rule = "F03", Note = "fremder Mandant, Version 2")]
    [Rule("F04", Title = "Abschluss: Versand nur aus offen, kein zweiter Versand", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F04", Proof = "FilingCil.Decide.f04", Level = "CilRefinement")]
    [Example(2, 4, Returns = 22, Rule = "F04", Note = "Versand fuehrt nach versandt")]
    [Example(6, 4, Returns = 6, Rule = "F04", Note = "kein Doppelversand, Version 1")]
    [Example(7, 4, Returns = 7, Rule = "F04", Note = "kein Doppelversand, Version 2")]
    [Example(10, 4, Returns = 10, Rule = "F04", Note = "kein Versand nach Storno")]
    [Rule("F05", Title = "Erlaubter Fall: freigegebener offener Vorgang wird versandt", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F05", Proof = "FilingCil.Decide.f05", Level = "CilRefinement")]
    [Example(2, 4, Returns = 22, Rule = "F05", Note = "Version 1")]
    [Example(3, 4, Returns = 39, Rule = "F05", Note = "Version 2")]
    [Rule("F06", Title = "Ablehnung: unzulaessiger Sendeversuch aendert nichts", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F06", Proof = "FilingCil.Decide.f06", Level = "CilRefinement")]
    [Example(0, 4, Returns = 0, Rule = "F06", Note = "ohne Freigabe")]
    [Example(1, 4, Returns = 1, Rule = "F06", Note = "ohne Freigabe, Version 2")]
    [Example(1, 5, Returns = 1, Rule = "F06", Note = "fremder Mandant")]
    [Example(4, 4, Returns = -1, Rule = "F06", Note = "ungueltige Kodierung ergibt den Fehlerwert")]
    [Rule("F07", Title = "Endzustand: versandt und storniert bleiben unveraendert", Owner = "Fachbereich Versand",
        Statement = "Spec.Filing.F07", Proof = "FilingCil.Decide.f07", Level = "CilRefinement")]
    [Example(6, 2, Returns = 6, Rule = "F07", Note = "Aenderung nach Versand")]
    [Example(8, 1, Returns = 8, Rule = "F07", Note = "Freigabe nach Storno")]
    [Example(10, 4, Returns = 10, Rule = "F07", Note = "Versand nach Storno")]
    [Example(11, 3, Returns = 11, Rule = "F07", Note = "Storno nach Storno")]
    public static int Decide(int state, int action)
    {
        if (state < 0 || state > 11 || action < 0 || action > 5)
        {
            return Error;
        }

        if (state == 4 || state == 5)
        {
            return Error;
        }

#if MUTANT_M4
        // Fehlervariante: Doppelversand. Ein versandter Vorgang sendet erneut.
        if ((state == 6 || state == 7) && action == 4)
        {
            return state + 16 * (state - 5);
        }
#endif
#if MUTANT_M6
        // Fehlervariante: Versand nach Storno.
        if ((state == 10 || state == 11) && action == 4)
        {
            return state - 4 + 16 * (state - 9);
        }
#endif

        // Versandt oder storniert: kein Ereignis aendert den Zustand.
        if (state >= 4)
        {
            return state;
        }

#if MUTANT_M2
        // Fehlervariante: Selbstfreigabe reicht.
        if (action == 0)
        {
            return state < 2 ? state + 2 : state;
        }
#endif

        // Offen: state = v + 2 * a.
        if (action == 1)
        {
            return state < 2 ? state + 2 : state;
        }

        if (action == 2)
        {
#if MUTANT_M1
            // Fehlervariante: alte Freigabe bleibt nach der Aenderung wirksam.
            return state == 0 ? 1 : state == 2 ? 3 : state;
#else
            return state == 0 || state == 2 ? 1 : state;
#endif
        }

        if (action == 3)
        {
            return state + 8;
        }

#if MUTANT_M3
        // Fehlervariante: fremder Mandant wird akzeptiert.
        if (action == 4 || action == 5)
#else
        if (action == 4)
#endif
        {
#if MUTANT_M5
            // Fehlervariante: jeder Versand wird blockiert.
            return state;
#else
            return state >= 2 ? state + 4 + 16 * (state - 1) : state;
#endif
        }

        return state;
    }
}
