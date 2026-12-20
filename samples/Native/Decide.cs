using Sizzle;

public static class Workflow
{
    private const int ApproveA = 0, ApproveB = 1, Edit = 2,
                      Cancel = 3, Send = 4, SendOther = 5;
    private const int EmitV1 = 22, EmitV2 = 39;

    // Die Projektion im Pilot ist klein genug für eine vollständige Fallanalyse.
    // 0..3 sind offen, 6 und 7 versandt, 8..11 storniert.
    // 2 und 3 sind offen und für die aktuelle Version von B genehmigt.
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

        if (state < 0 || state >= 12 || state == 4 || state == 5 ||
            action < 0 || action >= 6)
            return -1;

        if (state >= 4)
            return state;
        if (action == ApproveB && state < 2)
            return state + 2;
        if (action == Edit && (state == 0 || state == 2))
            return 1;
        if (action == Cancel)
            return state + 8;
        if (action == Send && state == 2)
            return EmitV1;
        if (action == Send && state == 3)
            return EmitV2;
        return state;
    }
}
