using Sizzle;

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

    private const int ApproveA = 0, ApproveB = 1, Edit = 2,
                      Cancel = 3, Send = 4, SendOther = 5;
    private const int EmitV1 = 22, EmitV2 = 39;

    [Verify]
    [Transition(InitialState = 0, StateCount = 12, ActionCount = 6)]
    public static int Decide(int state, int action)
    {
        Spec.State((int s) => s != 4 && s != 5);

        // Angestrebter Übergang für gültige Paare aus Zustand und Ereignis.
        Spec.Step(
            state >= 4 ? state :
            action == Cancel ? state + 8 :
            action == Edit && (state == 0 || state == 2) ? 1 :
            action == ApproveB && state < 2 ? state + 2 :
            action == Send && state == 2 ? EmitV1 :
            action == Send && state == 3 ? EmitV2 : state);

        // Eine Ausgabe muss von der aktuell genehmigten Version stammen.
        Spec.Ensures((int r) => r < 16 ||
            (r == EmitV1 && state == 2) || (r == EmitV2 && state == 3));

        // Selbstfreigabe bleibt wirkungslos. Eine neue Freigabe erfordert B.
        Spec.Ensures((int r) => (action != ApproveA || r == state) &&
            (r < 16 || state == 2 || state == 3) &&
            ((r != 2 && r != 3) || r == state || action == ApproveB));

        // Nur das Ereignis des eigenen Mandanten löst eine Ausgabe aus.
        Spec.Ensures((int r) => r < 16 || action == Send);

        // Versand setzt einen offenen Zustand voraus und schließt den Vorgang.
        Spec.Ensures((int r) => r < 16 ||
            (state < 4 && (r == EmitV1 || r == EmitV2)));

        // Ein erlaubter Versand muss tatsächlich ausgegeben werden.
        Spec.Ensures((int r) => action != Send ||
            (state != 2 && state != 3) || r >= 16);

        // Abgelehnte Sendeversuche lassen den Vorgang unverändert.
        Spec.Ensures((int r) => (action != SendOther &&
            (action != Send || state == 2 || state == 3)) || r == state);

        // Ein Endzustand bleibt unverändert.
        Spec.Ensures((int r) => state < 4 || r == state);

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
