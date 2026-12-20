using Sizzle.Filing.Encoding;

namespace Sizzle.Filing;

/// <summary>Der Entscheidungskern meldete den Fehlerwert oder eine nicht dekodierbare Ausgabe.</summary>
public sealed class FilingKernelException(string message) : InvalidOperationException(message);

/// <summary>
/// Einziger Zugang der Anwendung zum bewiesenen Entscheidungskern. Kodiert die Eingaben, ruft
/// <c>Filing.Core.Decide</c> und prueft den Fehlerwert, bevor die Ausgabe gelesen wird.
/// </summary>
public static class FilingKernel
{
    /// <summary>Entscheidet ein Ereignis. Wirft <see cref="FilingKernelException"/>, statt einen Fehlerwert weiterzugeben.</summary>
    public static FilingDecision Decide(FilingState state, FilingAction action)
    {
        int output = global::Filing.Core.Decide(FilingCodec.Encode(state), FilingCodec.Encode(action));
        if (output == global::Filing.Core.Error)
        {
            throw new FilingKernelException($"Der Entscheidungskern lehnte ({state}, {action}) als ungueltige Eingabe ab.");
        }

        if (!FilingCodec.TryDecodeOutput(output, out var decision))
        {
            throw new FilingKernelException($"Die Ausgabe {output} des Entscheidungskerns ist keine gueltige Kodierung.");
        }

        return decision;
    }
}
