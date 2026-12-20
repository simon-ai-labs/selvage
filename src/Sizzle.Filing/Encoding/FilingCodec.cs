namespace Sizzle.Filing.Encoding;

/// <summary>Phase eines Vorgangs. Die Zahlenwerte sind Teil der Kodierung.</summary>
public enum FilingPhase
{
    /// <summary>Der Vorgang kann bearbeitet, freigegeben, storniert oder versandt werden.</summary>
    Open = 0,

    /// <summary>Die Versandabsicht wurde erzeugt. Endzustand.</summary>
    Sent = 1,

    /// <summary>Der Vorgang wurde storniert. Endzustand.</summary>
    Cancelled = 2,
}

/// <summary>Ereignisse des Modells. Die Zahlenwerte sind Teil der Kodierung.</summary>
public enum FilingAction
{
    /// <summary>Freigabeversuch durch die erstellende Person A (ohne Wirkung).</summary>
    ApproveA = 0,

    /// <summary>Freigabe der aktuellen Version durch B.</summary>
    ApproveB = 1,

    /// <summary>Aenderung des Dokuments; hebt die Freigabe auf.</summary>
    Edit = 2,

    /// <summary>Storno.</summary>
    Cancel = 3,

    /// <summary>Sendeversuch im eigenen Mandanten.</summary>
    Send = 4,

    /// <summary>Sendeversuch aus einem fremden Mandanten.</summary>
    SendOther = 5,
}

/// <summary>Zustand eines Vorgangs im Modell: Version 1 oder 2, Freigabemerker, Phase.</summary>
public readonly record struct FilingState(int Version, bool Approved, FilingPhase Phase)
{
    /// <summary>Startzustand: Version 1, nicht freigegeben, offen.</summary>
    public static FilingState Initial => new(1, false, FilingPhase.Open);
}

/// <summary>Ergebnis einer Entscheidung: Folgezustand und Versandabsicht (0 = keine).</summary>
public readonly record struct FilingDecision(FilingState Next, int EmittedVersion)
{
    /// <summary>Wahr, wenn eine Versandabsicht erzeugt wurde.</summary>
    public bool Emits => EmittedVersion != 0;
}

/// <summary>
/// Kodierung <c>state = v + 2 * a + 4 * p</c> und <c>output = next + 16 * emittedVersion</c>.
/// Sie entspricht <c>Filing.encState</c>, <c>Filing.encAction</c> und <c>Filing.decOutput</c> in
/// <c>proofs/Filing/Encoding.lean</c>. Ungueltige Werte werden nie als gueltiger Zustand gelesen.
/// </summary>
public static class FilingCodec
{
    /// <summary>Kodiert einen Zustand. Nicht darstellbare Zustaende loesen eine Ausnahme aus.</summary>
    public static int Encode(FilingState state)
    {
        if (!IsValid(state))
        {
            throw new ArgumentException($"Zustand {state} liegt ausserhalb des Modells.", nameof(state));
        }

        return (state.Version - 1) + (state.Approved ? 2 : 0) + 4 * (int)state.Phase;
    }

    /// <summary>Kodiert ein Ereignis.</summary>
    public static int Encode(FilingAction action)
    {
        if (!Enum.IsDefined(action))
        {
            throw new ArgumentOutOfRangeException(nameof(action), action, "Unbekanntes Ereignis.");
        }

        return (int)action;
    }

    /// <summary>Dekodiert einen Zustand. Liefert <c>false</c> fuer jede ungueltige Zahl, auch fuer 4 und 5.</summary>
    public static bool TryDecodeState(int code, out FilingState state)
    {
        state = default;
        if (code < 0 || code > 11)
        {
            return false;
        }

        var candidate = new FilingState((code & 1) + 1, (code & 2) != 0, (FilingPhase)(code >> 2));
        if (!IsValid(candidate))
        {
            return false;
        }

        state = candidate;
        return true;
    }

    /// <summary>Dekodiert die Ausgabe des Entscheidungskerns. Der Fehlerwert und jede unbekannte Zahl ergeben <c>false</c>.</summary>
    public static bool TryDecodeOutput(int output, out FilingDecision decision)
    {
        decision = default;
        if (output < 0)
        {
            return false;
        }

        int emitted = output >> 4;
        if (emitted > 2 || !TryDecodeState(output & 15, out var next))
        {
            return false;
        }

        // Eine Versandabsicht gibt es nur zusammen mit dem Uebergang nach "versandt" und fuer die aktuelle Version.
        if (emitted != 0 && (next.Phase != FilingPhase.Sent || emitted != next.Version))
        {
            return false;
        }

        decision = new FilingDecision(next, emitted);
        return true;
    }

    /// <summary>Zulaessig sind Version 1 oder 2 und jede Phase; "versandt" setzt eine Freigabe voraus.</summary>
    public static bool IsValid(FilingState state)
        => state.Version is 1 or 2
            && Enum.IsDefined(state.Phase)
            && (state.Phase != FilingPhase.Sent || state.Approved);
}
